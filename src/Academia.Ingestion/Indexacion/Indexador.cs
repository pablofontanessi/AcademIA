using System.Diagnostics;
using Academia.Domain;
using Academia.Ingestion.Embeddings;
using Academia.Ingestion.Extraccion;
using Academia.Ingestion.Fragmentacion;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pgvector;

namespace Academia.Ingestion.Indexacion;

/// <summary>
/// Paso 5 de la ingesta: une los pasos 2, 3 y 4 y guarda el resultado en el indice.
/// <list type="number">
/// <item>Fichas: arma la ficha de cada proyecto vigente y vuelve a calcular el vector solo de las que cambiaron
/// (metadatos, informe final nuevo o estado "en curso" vencido). Borra las de proyectos que ya no existen.</item>
/// <item>Documentos: por cada documento pendiente extrae el texto, lo fragmenta, calcula los vectores (con cache)
/// y guarda paginas, chunks y estado Indexado en una sola transaccion.</item>
/// </list>
/// Errores:
/// <list type="bullet">
/// <item>Del contenido (PDF sin texto o que no se puede leer): el documento queda en Error con
/// <see cref="Documento.ErrorIndexacion"/> y no se reintenta hasta que el archivo cambie.</item>
/// <item>Del entorno (modelo no encontrado, base caida): el documento sigue Pendiente y se reintenta en la proxima corrida.</item>
/// </list>
/// El modelo y el tokenizador se cargan recien cuando hay algo que calcular, para que la sincronizacion del Paso 1
/// funcione aunque falte el modelo y para no ocupar memoria en las corridas sin novedades.
/// </summary>
public sealed class Indexador(
    IRepositorioIndice repositorio,
    IExtractorTexto extractor,
    Func<IContadorTokens> tokens,
    Func<Fragmentador> fragmentador,
    Func<IGeneradorEmbeddings> generador,
    Func<CacheEmbeddings> cache,
    IOptions<OpcionesModelo> modelo,
    IOptions<OpcionesIngesta> ingesta,
    TimeProvider reloj,
    ILogger<Indexador> log) : IIndexador
{
    /// <summary>Largo maximo de chunks.seccion en la base.</summary>
    public const int MaximoSeccion = 300;

    private readonly string _modelo = modelo.Value.Nombre;
    private CacheEmbeddings? _cache;

    public async Task IndexarAsync(Corrida corrida, IReadOnlyDictionary<int, Documento> documentos, IReadOnlyList<Proyecto> proyectos,
        bool reindexar, CancellationToken ct)
    {
        try
        {
            await ActualizarFichasAsync(corrida, documentos, proyectos, reindexar, ct);
            await IndexarDocumentosAsync(corrida, documentos, proyectos, reindexar, ct);
        }
        catch (ErrorEntorno e)
        {
            // Sin modelo o sin tokenizador no se puede indexar nada: un solo error para la corrida, los documentos siguen pendientes.
            corrida.Errores++;
            corrida.TieneNovedades = true;
            corrida.Mensaje = e.Message;
            log.LogError("No se pudo indexar: {Mensaje}", e.Message);
        }
        finally
        {
            _cache?.Guardar();
        }
    }

    /// <summary>Documentos que entran en esta corrida, en orden de id_act.</summary>
    public IReadOnlyList<Documento> Seleccionar(IEnumerable<Documento> documentos, bool reindexar)
    {
        var seleccion = documentos
            .Where(d => d.RutaCopia is not null && d.Estado switch
            {
                EstadoDocumento.Pendiente => true,
                // Si cambio el modelo, los vectores viejos no son comparables con los de las preguntas: se rehacen.
                // Si cambiaron los datos del proyecto en MySQL (titulo, carrera, año), el encabezado de cada fragmento
                // y su vector quedaron viejos (CU-08).
                EstadoDocumento.Indexado => reindexar || d.ModeloEmbedding != _modelo
                                            || d.Proyecto?.FechaSincronizacion > d.FechaIndexacion,
                EstadoDocumento.Error => reindexar && d.ErrorIndexacion,
                _ => false
            })
            .OrderBy(d => d.IdAct);
        var max = ingesta.Value.MaxDocumentosPorCorrida;
        return (max > 0 ? seleccion.Take(max) : seleccion).ToList();
    }

    // ---------------------------------------------------------------- fichas

    private async Task ActualizarFichasAsync(Corrida corrida, IReadOnlyDictionary<int, Documento> documentos,
        IReadOnlyList<Proyecto> proyectos, bool reindexar, CancellationToken ct)
    {
        // "Con informe final" = tiene una actividad FINALIZACION con archivo, aunque no se haya podido indexar
        // (escaneado, duplicado de otro): la ficha no debe decir que no hay informe.
        var conInforme = documentos.Values.Where(d => d.Estado != EstadoDocumento.Baja).Select(d => d.IdInv).ToHashSet();
        var hoy = DateOnly.FromDateTime(reloj.GetLocalNow().Date);
        var contador = Cargar(tokens, "el tokenizador");

        var guardadas = (await repositorio.CargarFichasAsync(ct)).ToDictionary(f => f.IdInv);
        var cambiadas = new List<(Proyecto Proyecto, Fragmento Ficha)>();
        foreach (var p in proyectos.Where(p => p.Vigente).OrderBy(p => p.IdInv))
        {
            var ficha = FichaProyecto.Construir(p, conInforme.Contains(p.IdInv), hoy, contador);
            var igual = guardadas.TryGetValue(p.IdInv, out var g)
                        && g.TieneEmbedding && g.Texto == ficha.Texto && g.Contexto == ficha.Contexto;
            if (reindexar || !igual) cambiadas.Add((p, ficha));
        }
        var vigentes = proyectos.Where(p => p.Vigente).Select(p => p.IdInv).ToHashSet();
        var borrar = guardadas.Keys.Where(id => !vigentes.Contains(id)).ToList();
        if (cambiadas.Count == 0 && borrar.Count == 0) return;

        log.LogInformation("Fichas: {Cambiadas} nuevas o cambiadas, {Borrar} a borrar.", cambiadas.Count, borrar.Count);
        var vectores = Vectorizar(cambiadas.Select(c => c.Ficha.TextoParaEmbedding).ToList(), "fichas", ct);
        var chunks = cambiadas.Select((c, i) => ACrear(c.Ficha, c.Proyecto.IdInv, null, vectores[i])).ToList();
        await repositorio.GuardarFichasAsync(chunks, borrar, ct);

        corrida.Fichas += cambiadas.Count + borrar.Count;
        corrida.TieneNovedades = true;
    }

    // ---------------------------------------------------------------- documentos

    private async Task IndexarDocumentosAsync(Corrida corrida, IReadOnlyDictionary<int, Documento> documentos,
        IReadOnlyList<Proyecto> proyectos, bool reindexar, CancellationToken ct)
    {
        var seleccion = Seleccionar(documentos.Values, reindexar);
        if (seleccion.Count == 0) return;

        var porId = proyectos.ToDictionary(p => p.IdInv);
        log.LogInformation("Indexando {Cantidad} documentos con {Modelo}...", seleccion.Count, _modelo);
        var total = Stopwatch.StartNew();

        for (var i = 0; i < seleccion.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var doc = seleccion[i];
            var reloj = Stopwatch.StartNew();
            var resultado = await IndexarDocumentoAsync(doc, porId.GetValueOrDefault(doc.IdInv) ?? doc.Proyecto, ct);
            Registrar(corrida, doc, resultado);

            var restantes = seleccion.Count - i - 1;
            var eta = restantes == 0 ? "" : $", quedan {restantes} (~{Minutos(total.Elapsed / (i + 1) * restantes)})";
            log.LogInformation("[{N}/{Total}] Actividad {IdAct} ({Archivo}): {Resultado} en {Tiempo}{Eta}",
                i + 1, seleccion.Count, doc.IdAct, doc.NombreArchivo, resultado.Descripcion, Minutos(reloj.Elapsed), eta);
        }
    }

    private async Task<ResultadoIndexacion> IndexarDocumentoAsync(Documento doc, Proyecto? proyecto, CancellationToken ct)
    {
        if (!File.Exists(doc.RutaCopia))
            return ResultadoIndexacion.Reintentar($"No se encontro la copia interna: {doc.RutaCopia}");
        if (proyecto is null)
            return ResultadoIndexacion.Reintentar($"No se encontro el proyecto {doc.IdInv}.");

        // Pasos 2 y 3. Una falla aca es del PDF: no tiene sentido reintentarlo sin que cambie el archivo.
        DocumentoExtraido extraido;
        DocumentoFragmentado fragmentado;
        try
        {
            extraido = extractor.Extraer(doc.RutaCopia!, ct);
            if (extraido.MotivoError is { } motivo)
                return await MarcarErrorContenidoAsync(doc, motivo, ct);
            fragmentado = Cargar(fragmentador, "el fragmentador").Fragmentar(extraido, ContextoDocumento.Desde(proyecto));
            if (fragmentado.Fragmentos.Count == 0)
                return await MarcarErrorContenidoAsync(doc, "No quedo ningun fragmento con texto util para indexar.", ct);
        }
        catch (Exception e) when (e is not (OperationCanceledException or ErrorEntorno))
        {
            log.LogDebug(e, "Error leyendo {Archivo}", doc.RutaCopia);
            return await MarcarErrorContenidoAsync(doc, $"No se pudo leer el PDF: {e.Message}", ct);
        }

        // Paso 4.
        var fragmentos = fragmentado.Fragmentos;
        float[][] vectores;
        try
        {
            vectores = Vectorizar(fragmentos.Select(f => f.TextoParaEmbedding).ToList(), doc.NombreArchivo, ct);
        }
        catch (Exception e) when (e is not (OperationCanceledException or ErrorEntorno))
        {
            log.LogError(e, "No se pudieron calcular los vectores de {Archivo}.", doc.NombreArchivo);
            return ResultadoIndexacion.Reintentar($"No se pudieron calcular los vectores: {e.Message}");
        }

        // Paso 5: todo o nada.
        var paginas = extraido.Paginas
            .Select(p => new Pagina { DocumentoId = doc.DocumentoId, NumeroPagina = p.Numero, Texto = p.Texto })
            .ToList();
        var chunks = fragmentos.Select((f, i) => ACrear(f, doc.IdInv, doc.DocumentoId, vectores[i])).ToList();

        var anterior = EstadoIndexacion.De(doc);
        doc.Estado = EstadoDocumento.Indexado;
        doc.Motivo = null;
        doc.ErrorIndexacion = false;
        doc.Idioma = extraido.Idioma;
        doc.TotalPaginas = extraido.Paginas.Count;
        doc.TotalChunks = chunks.Count;
        doc.ModeloEmbedding = _modelo;
        doc.FechaIndexacion = Ahora();
        doc.FechaActualizacion = doc.FechaIndexacion.Value;
        try
        {
            await repositorio.GuardarIndexacionAsync(doc, paginas, chunks, ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            anterior.Restaurar(doc);
            log.LogError(e, "No se pudo guardar la indexacion de {Archivo}.", doc.NombreArchivo);
            return ResultadoIndexacion.Reintentar($"No se pudo guardar en el indice: {e.Message}");
        }

        foreach (var advertencia in extraido.Advertencias)
            log.LogWarning("Actividad {IdAct} ({Archivo}): {Advertencia}", doc.IdAct, doc.NombreArchivo, advertencia);
        var detalle = $"{chunks.Count} fragmentos, {paginas.Count} paginas";
        if (extraido.DatosEnmascarados > 0) detalle += $", {extraido.DatosEnmascarados} datos personales enmascarados";
        if (fragmentado.Descartados.Count > 0) detalle += $", {fragmentado.Descartados.Count} fragmentos descartados";
        return ResultadoIndexacion.Indexado(detalle);
    }

    private async Task<ResultadoIndexacion> MarcarErrorContenidoAsync(Documento doc, string motivo, CancellationToken ct)
    {
        var repetido = doc is { Estado: EstadoDocumento.Error, ErrorIndexacion: true } && doc.Motivo == motivo;
        var anterior = EstadoIndexacion.De(doc);
        doc.Estado = EstadoDocumento.Error;
        doc.Motivo = motivo;
        doc.ErrorIndexacion = true;
        doc.Idioma = null;
        doc.TotalPaginas = null;
        doc.TotalChunks = null;
        doc.ModeloEmbedding = null;
        doc.FechaIndexacion = null;
        doc.FechaActualizacion = Ahora();
        try
        {
            // Si estaba indexado (reindexacion), su contenido anterior se borra: ya no corresponde al resultado actual.
            await repositorio.GuardarDocumentoAsync(doc, borrarContenidoIndexado: true, ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            anterior.Restaurar(doc);
            log.LogError(e, "No se pudo registrar el error de {Archivo}.", doc.NombreArchivo);
            return ResultadoIndexacion.Reintentar($"{motivo} (y no se pudo registrar el error: {e.Message})");
        }
        return ResultadoIndexacion.ErrorContenido(motivo, esNovedad: !repetido);
    }

    // ---------------------------------------------------------------- auxiliares

    private float[][] Vectorizar(IReadOnlyList<string> textos, string que, CancellationToken ct)
    {
        _cache ??= Cargar(cache, "el cache de vectores");
        var claves = textos.Select(t => CacheEmbeddings.Clave(_modelo, t)).ToList();
        var faltan = claves.Count(c => !_cache.Intentar(c, out _));
        // Todo en cache: no hace falta cargar el modelo (unos segundos y 1,5 GB de memoria).
        if (faltan == 0) return _cache.Obtener(new SinModelo(_modelo), textos, ct);

        var gen = Cargar(generador, "el modelo de embeddings");
        if (gen.Modelo != _modelo)
            throw new ErrorEntorno($"El modelo cargado ({gen.Modelo}) no coincide con Modelo:Nombre ({_modelo}).");
        var cronometro = Stopwatch.StartNew();
        return _cache.Obtener(gen, textos, ct, (hechos, total) =>
        {
            if (hechos < total)
                log.LogInformation("  {Que}: {Hechos}/{Total} vectores ({Tiempo})", que, hechos, total, Minutos(cronometro.Elapsed));
        });
    }

    private static Chunk ACrear(Fragmento f, int idInv, Guid? documentoId, float[] vector) => new()
    {
        Tipo = f.Tipo,
        IdInv = idInv,
        DocumentoId = documentoId,
        Indice = f.Indice,
        PaginaInicio = f.PaginaInicio,
        PaginaFin = f.PaginaFin,
        Seccion = f.Seccion is { Length: > MaximoSeccion } s ? s[..(MaximoSeccion - 1)] + "…" : f.Seccion,
        Contexto = f.Contexto,
        Texto = f.Texto,
        Tokens = f.Tokens,
        Embedding = new Vector(vector)
    };

    private void Registrar(Corrida corrida, Documento doc, ResultadoIndexacion r)
    {
        corrida.Contar(r.Tipo);
        if (!r.EsNovedad) return;
        corrida.TieneNovedades = true;
        corrida.Detalles.Add(new CorridaDetalle
        {
            IdAct = doc.IdAct,
            DocumentoId = doc.DocumentoId,
            NombreArchivo = doc.NombreArchivo,
            Resultado = r.Tipo,
            Motivo = r.Descripcion,
            Fecha = Ahora()
        });
    }

    /// <summary>Carga un componente pesado; si falta un archivo (modelo, tokenizador) es un error del entorno, no del documento.</summary>
    private static T Cargar<T>(Func<T> fabrica, string que)
    {
        try
        {
            return fabrica();
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            throw new ErrorEntorno($"No se pudo cargar {que}: {e.GetBaseException().Message}", e);
        }
    }

    private DateTime Ahora() => IngestionRunner.TruncarAMicrosegundos(reloj.GetUtcNow().UtcDateTime);

    private static string Minutos(TimeSpan t) => t.TotalMinutes >= 1 ? $"{t.TotalMinutes:0.0} min" : $"{t.TotalSeconds:0} s";

    private sealed class ErrorEntorno(string mensaje, Exception? interna = null) : Exception(mensaje, interna);

    /// <summary>Generador para cuando todos los vectores estan en el cache: nunca se llama.</summary>
    private sealed class SinModelo(string modelo) : IGeneradorEmbeddings
    {
        public string Modelo => modelo;
        public int Dimension => Chunk.DimensionEmbedding;
        public float[][] Generar(IReadOnlyList<string> textos, CancellationToken ct = default, Action<int>? progreso = null) =>
            throw new InvalidOperationException("No deberia calcularse ningun vector.");
    }

    /// <summary>Datos de indexacion del documento antes de cambiarlos, para dejarlo como estaba si no se pudo guardar.</summary>
    private sealed record EstadoIndexacion(EstadoDocumento Estado, string? Motivo, bool ErrorIndexacion, string? Idioma,
        int? TotalPaginas, int? TotalChunks, string? ModeloEmbedding, DateTime? FechaIndexacion, DateTime FechaActualizacion)
    {
        public static EstadoIndexacion De(Documento d) => new(d.Estado, d.Motivo, d.ErrorIndexacion, d.Idioma,
            d.TotalPaginas, d.TotalChunks, d.ModeloEmbedding, d.FechaIndexacion, d.FechaActualizacion);

        public void Restaurar(Documento d)
        {
            d.Estado = Estado;
            d.Motivo = Motivo;
            d.ErrorIndexacion = ErrorIndexacion;
            d.Idioma = Idioma;
            d.TotalPaginas = TotalPaginas;
            d.TotalChunks = TotalChunks;
            d.ModeloEmbedding = ModeloEmbedding;
            d.FechaIndexacion = FechaIndexacion;
            d.FechaActualizacion = FechaActualizacion;
        }
    }

    private sealed record ResultadoIndexacion(ResultadoArchivo Tipo, string Descripcion, bool EsNovedad)
    {
        public static ResultadoIndexacion Indexado(string detalle) => new(ResultadoArchivo.Indexado, detalle, true);
        public static ResultadoIndexacion ErrorContenido(string motivo, bool esNovedad) => new(ResultadoArchivo.Error, motivo, esNovedad);
        /// <summary>Error del entorno: el documento sigue pendiente y se reintenta en la proxima corrida.</summary>
        public static ResultadoIndexacion Reintentar(string motivo) => new(ResultadoArchivo.Error, motivo + " Se reintenta en la proxima corrida.", true);
    }
}
