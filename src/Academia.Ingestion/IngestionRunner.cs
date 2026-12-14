using Academia.Domain;
using Academia.Ingestion.Reportes;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Academia.Ingestion;

/// <summary>Codigos de salida del exe (y del .bat).</summary>
public enum CodigoSalida
{
    Ok = 0,
    ConErrores = 1,
    CorridaEnCurso = 2,
    Fallida = 3
}

public sealed record ResultadoEjecucion(CodigoSalida Codigo, Corrida? Corrida);

/// <summary>
/// Paso 1 de la ingesta. Sincroniza el indice con el sistema de investigaciones:
/// <list type="number">
/// <item>Toma el bloqueo de corrida unica.</item>
/// <item>Lee de MySQL los proyectos y las actividades indexables (FINALIZACION) con archivo.</item>
/// <item>Actualiza los metadatos de los proyectos.</item>
/// <item>Da de baja los documentos cuya actividad ya no existe o dejo de ser indexable.</item>
/// <item>Por cada actividad: detecta si es nueva, si cambio (tamano/fecha y luego hash) o si es duplicada;
/// copia el PDF a la carpeta interna y deja el documento en estado Pendiente para los pasos 2 a 5.</item>
/// <item>Paso 5 (si hay <see cref="IIndexador"/>): actualiza las fichas e indexa los documentos pendientes.</item>
/// <item>Registra la corrida y el resultado de cada archivo con novedades.</item>
/// <item>Paso 6: escribe el reporte de la corrida en CarpetaDatos\reportes (corridas manuales o con novedades).</item>
/// </list>
/// El sitio PHP no se modifica: los PDF originales quedan donde los usa el visor.
/// </summary>
public sealed class IngestionRunner(
    IFuenteInvestigaciones fuente,
    IRepositorioIndice repositorio,
    IRunLock bloqueo,
    IOptions<OpcionesIngesta> opciones,
    TimeProvider reloj,
    ILogger<IngestionRunner> log,
    IIndexador? indexador = null)
{
    private readonly OpcionesIngesta _op = opciones.Value;
    private readonly ResolvedorRutas _rutas = new(opciones.Value.RaizSitio);

    /// <param name="reindexar">True para rehacer tambien los documentos ya indexados (ver <see cref="IIndexador"/>).</param>
    public async Task<ResultadoEjecucion> EjecutarAsync(ModoCorrida modo, CancellationToken ct, bool reindexar = false)
    {
        using var tomado = bloqueo.IntentarAdquirir();
        if (tomado is null)
        {
            log.LogWarning("Ya hay una corrida de ingesta en curso. Se cancela esta ejecucion.");
            return new(CodigoSalida.CorridaEnCurso, null);
        }

        var corrida = new Corrida { Inicio = Ahora(), Modo = modo };
        try
        {
            await ProcesarAsync(corrida, reindexar, ct);
            corrida.Estado = corrida.Errores > 0 ? EstadoCorrida.ConErrores : EstadoCorrida.Ok;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            corrida.Estado = EstadoCorrida.Fallida;
            corrida.Mensaje = "Corrida cancelada.";
            corrida.TieneNovedades = true;
            log.LogWarning("Corrida cancelada.");
        }
        catch (Exception e)
        {
            corrida.Estado = EstadoCorrida.Fallida;
            corrida.Mensaje = e.Message;
            corrida.TieneNovedades = true;
            log.LogError(e, "La corrida fallo: {Mensaje}", e.Message);
        }

        corrida.Fin = Ahora();
        await GuardarCorridaAsync(corrida);
        Resumir(corrida);
        if (corrida.Modo == ModoCorrida.Manual || corrida.TieneNovedades)
            await EscribirReporteAsync(corrida);

        var codigo = corrida.Estado switch
        {
            EstadoCorrida.Ok => CodigoSalida.Ok,
            EstadoCorrida.ConErrores => CodigoSalida.ConErrores,
            _ => CodigoSalida.Fallida
        };
        return new(codigo, corrida);
    }

    private async Task ProcesarAsync(Corrida corrida, bool reindexar, CancellationToken ct)
    {
        Directory.CreateDirectory(_op.CarpetaDocumentos);
        Directory.CreateDirectory(_op.CarpetaTemporal);
        LimpiarTemporales();

        var origen = await fuente.LeerAsync(_op.TiposEfectivos, ct);
        log.LogDebug("Origen: {Proyectos} proyectos, {Actividades} actividades indexables.", origen.Proyectos.Count, origen.Actividades.Count);

        await repositorio.SincronizarProyectosAsync(origen.Proyectos, Ahora(), ct);
        var documentos = await repositorio.CargarDocumentosAsync(ct);

        var candidatas = origen.Actividades
            .GroupBy(a => a.IdAct).Select(g => g.First())
            .OrderBy(a => a.IdAct)
            .ToList();
        corrida.Candidatos = candidatas.Count;

        if (candidatas.Count == 0 && documentos.Values.Any(d => d.Estado != EstadoDocumento.Baja))
            throw new InvalidOperationException(
                "El sistema de investigaciones no devolvio ninguna actividad indexable, pero el indice tiene documentos activos. " +
                "Se aborta para no dar de baja todo el indice (revisar la conexion a MySQL y Ingesta:TiposActividadIndexables).");

        // Primero las bajas, para que un duplicado de un documento dado de baja se reactive en esta misma corrida.
        var vigentes = candidatas.Select(a => a.IdAct).ToHashSet();
        foreach (var doc in documentos.Values.Where(d => d.Estado != EstadoDocumento.Baja && !vigentes.Contains(d.IdAct)).ToList())
        {
            ct.ThrowIfCancellationRequested();
            await EjecutarSeguroAsync(corrida, doc.IdAct, doc.NombreArchivo, () => DarDeBajaAsync(doc,
                "La actividad ya no existe o dejo de ser un informe final con archivo.", ct));
        }

        foreach (var actividad in candidatas)
        {
            ct.ThrowIfCancellationRequested();
            await EjecutarSeguroAsync(corrida, actividad.IdAct, NombreDe(actividad.RutaPdf),
                () => ProcesarActividadAsync(actividad, documentos, ct));
        }

        if (indexador is not null)
            await indexador.IndexarAsync(corrida, documentos, origen.Proyectos, reindexar, ct);
    }

    /// <summary>Procesa una actividad y registra el resultado; un fallo inesperado afecta solo a ese archivo.</summary>
    private async Task EjecutarSeguroAsync(Corrida corrida, int idAct, string nombre, Func<Task<Resultado>> accion)
    {
        Resultado r;
        try
        {
            r = await accion();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception e)
        {
            log.LogError(e, "Error inesperado procesando la actividad {IdAct} ({Archivo}).", idAct, nombre);
            r = new Resultado(ResultadoArchivo.Error, null, $"Error inesperado: {e.Message}", EsNovedad: true);
        }

        corrida.Contar(r.Tipo);
        if (!r.EsNovedad)
        {
            log.LogDebug("Actividad {IdAct} ({Archivo}): {Resultado}.", idAct, nombre, r.Tipo);
            return;
        }

        corrida.TieneNovedades = true;
        corrida.Detalles.Add(new CorridaDetalle
        {
            IdAct = idAct,
            DocumentoId = r.Documento?.DocumentoId,
            NombreArchivo = nombre,
            Resultado = r.Tipo,
            Motivo = r.Motivo,
            Fecha = Ahora()
        });

        var nivel = r.Tipo == ResultadoArchivo.Error ? LogLevel.Warning : LogLevel.Information;
        log.Log(nivel, "Actividad {IdAct} ({Archivo}): {Resultado}{Motivo}", idAct, nombre, r.Tipo,
            r.Motivo is null ? "" : $" - {r.Motivo}");
    }

    private async Task<Resultado> ProcesarActividadAsync(ActividadOrigen act, Dictionary<int, Documento> documentos, CancellationToken ct)
    {
        documentos.TryGetValue(act.IdAct, out var existente);
        var nombre = NombreDe(act.RutaPdf);

        if (!_op.ExtensionesEfectivas.Contains(Path.GetExtension(nombre).ToLowerInvariant()))
        {
            if (existente is not null && existente.Estado != EstadoDocumento.Baja)
                return await DarDeBajaAsync(existente, $"El archivo de la actividad ahora es '{nombre}', extension no soportada.", ct);
            return new Resultado(ResultadoArchivo.Ignorado, existente, $"Extension no soportada en el piloto: {nombre}", EsNovedad: false);
        }

        string? ruta;
        try
        {
            ruta = _rutas.Resolver(act.RutaPdf);
        }
        catch (RutaFueraDelSitioException e)
        {
            return await RegistrarErrorAsync(act, existente, documentos, e.Message, ct);
        }
        if (ruta is null)
            return await RegistrarErrorAsync(act, existente, documentos, $"No se encontro el archivo en el sitio: {act.RutaPdf}", ct);

        var info = new FileInfo(ruta);
        var fechaOrigen = TruncarAMicrosegundos(info.LastWriteTimeUtc);
        var rutaPublica = "/" + Path.GetRelativePath(_op.RaizSitio, ruta).Replace('\\', '/');

        // Camino rapido: mismo archivo, mismo tamano y fecha -> sin cambios, sin leer el PDF.
        if (existente is not null && SinCambiosAparentes(existente, act, info.Length, fechaOrigen, documentos))
        {
            // La fecha, el tipo o el proyecto de la actividad pueden cambiar sin que cambie el archivo.
            var cambioActividad = existente.IdInv != act.IdInv || existente.TipoActividad != act.TipoActividad
                || existente.FechaActividad != act.Fecha || existente.RutaPublica != rutaPublica;
            if (cambioActividad)
            {
                ActualizarDatosActividad(existente, act, nombre);
                existente.RutaPublica = rutaPublica;
                existente.FechaActualizacion = Ahora();
                await repositorio.GuardarDocumentoAsync(existente, false, ct);
            }
            return new Resultado(ResultadoArchivo.SinCambios, existente, null, EsNovedad: false);
        }

        // Recien escrito -> probablemente se esta subiendo. Una fecha futura (otro reloj) no se considera "en uso".
        var antiguedad = Ahora() - info.LastWriteTimeUtc;
        if (antiguedad >= TimeSpan.Zero && antiguedad < TimeSpan.FromSeconds(_op.SegundosEstabilidadArchivo))
            return new Resultado(ResultadoArchivo.EnUso, existente, "Archivo modificado recien; se procesa en la proxima corrida.", EsNovedad: false);

        ResultadoCopia copia;
        try
        {
            copia = await CopiadorDocumentos.CopiarConHashAsync(ruta, _op.CarpetaTemporal, ct);
        }
        catch (ArchivoEnUsoException)
        {
            return new Resultado(ResultadoArchivo.EnUso, existente, "Archivo en uso; se procesa en la proxima corrida.", EsNovedad: false);
        }

        try
        {
            return await RegistrarCopiaAsync(act, existente, documentos, nombre, rutaPublica, copia, fechaOrigen, ct);
        }
        finally
        {
            CopiadorDocumentos.BorrarSinError(copia.RutaTemporal);
        }
    }

    private async Task<Resultado> RegistrarCopiaAsync(ActividadOrigen act, Documento? existente, Dictionary<int, Documento> documentos,
        string nombre, string rutaPublica, ResultadoCopia copia, DateTime fechaOrigen, CancellationToken ct)
    {
        var ahora = Ahora();

        // Mismo contenido que lo ya registrado (el archivo se "toco" o se renombro): solo se actualizan los datos del origen.
        // Incluye el PDF que ya fallo al indexarse por su contenido: se reintenta recien cuando el contenido cambie.
        var mismoContenido = existente is { TieneContenidoPropio: true } || existente is { Estado: EstadoDocumento.Error, ErrorIndexacion: true };
        if (mismoContenido && existente!.HashSha256 == copia.HashSha256 && File.Exists(existente.RutaCopia))
        {
            ActualizarDatosActividad(existente, act, nombre);
            existente.RutaPublica = rutaPublica;
            existente.TamanoBytes = copia.TamanoBytes;
            existente.FechaModificacionOrigen = fechaOrigen;
            existente.FechaActualizacion = ahora;
            await repositorio.GuardarDocumentoAsync(existente, false, ct);
            return new Resultado(ResultadoArchivo.SinCambios, existente, null, EsNovedad: false);
        }

        var original = documentos.Values.FirstOrDefault(d =>
            d.IdAct != act.IdAct && d.TieneContenidoPropio && d.HashSha256 == copia.HashSha256);

        var doc = existente ?? NuevoDocumento(act, ahora);
        var teniaContenido = existente is not null;
        var copiaAnterior = existente?.RutaCopia;
        var estadoAnterior = existente?.Estado;
        var hashAnterior = existente?.HashSha256;

        ActualizarDatosActividad(doc, act, nombre);
        doc.RutaPublica = rutaPublica;
        doc.TamanoBytes = copia.TamanoBytes;
        doc.FechaModificacionOrigen = fechaOrigen;
        doc.FechaActualizacion = ahora;
        if (!string.IsNullOrEmpty(hashAnterior) && hashAnterior != copia.HashSha256) doc.Version++;
        doc.HashSha256 = copia.HashSha256;
        LimpiarDatosDeIndexacion(doc);

        if (original is not null)
        {
            doc.Estado = EstadoDocumento.Duplicado;
            doc.DuplicadoDe = original.DocumentoId;
            doc.Motivo = $"Mismo contenido que la actividad {original.IdAct} ({original.NombreArchivo}).";
            doc.RutaCopia = null;
            await repositorio.GuardarDocumentoAsync(doc, teniaContenido, ct);
            documentos[act.IdAct] = doc;
            if (copiaAnterior is not null) CopiadorDocumentos.BorrarSinError(copiaAnterior);
            var esNovedadDup = estadoAnterior != EstadoDocumento.Duplicado || hashAnterior != copia.HashSha256;
            return new Resultado(ResultadoArchivo.Duplicado, doc, doc.Motivo, esNovedadDup);
        }

        var destino = Path.Combine(_op.CarpetaDocumentos, $"{act.IdAct}_{copia.HashSha256[..12]}.pdf");
        File.Move(copia.RutaTemporal, destino, overwrite: true);

        doc.RutaCopia = destino;
        doc.Estado = EstadoDocumento.Pendiente;
        doc.Motivo = null;
        doc.DuplicadoDe = null;

        try
        {
            await repositorio.GuardarDocumentoAsync(doc, teniaContenido, ct);
            documentos[act.IdAct] = doc;
        }
        catch
        {
            if (!string.Equals(destino, copiaAnterior, StringComparison.OrdinalIgnoreCase))
                CopiadorDocumentos.BorrarSinError(destino);
            throw;
        }

        if (copiaAnterior is not null && !string.Equals(copiaAnterior, destino, StringComparison.OrdinalIgnoreCase))
            CopiadorDocumentos.BorrarSinError(copiaAnterior);

        var tipo = existente is null
            ? ResultadoArchivo.Nuevo
            : estadoAnterior is EstadoDocumento.Pendiente or EstadoDocumento.Indexado
                ? ResultadoArchivo.Modificado
                : ResultadoArchivo.Reactivado;
        var motivo = tipo == ResultadoArchivo.Nuevo ? null : $"Version {doc.Version}.";
        return new Resultado(tipo, doc, motivo, EsNovedad: true);
    }

    private async Task<Resultado> RegistrarErrorAsync(ActividadOrigen act, Documento? existente, Dictionary<int, Documento> documentos,
        string motivo, CancellationToken ct)
    {
        var repetido = existente is { Estado: EstadoDocumento.Error } && existente.Motivo == motivo;
        var doc = existente ?? NuevoDocumento(act, Ahora());
        if (!repetido)
        {
            // Si estaba indexado, sus paginas y chunks se conservan pero dejan de ser consultables (estado Error).
            ActualizarDatosActividad(doc, act, NombreDe(act.RutaPdf));
            doc.Estado = EstadoDocumento.Error;
            doc.ErrorIndexacion = false;
            doc.Motivo = motivo;
            doc.FechaActualizacion = Ahora();
            await repositorio.GuardarDocumentoAsync(doc, false, ct);
            documentos[act.IdAct] = doc;
        }
        return new Resultado(ResultadoArchivo.Error, doc, motivo, EsNovedad: !repetido);
    }

    private async Task<Resultado> DarDeBajaAsync(Documento doc, string motivo, CancellationToken ct)
    {
        var copia = doc.RutaCopia;
        doc.Estado = EstadoDocumento.Baja;
        doc.Motivo = motivo;
        doc.RutaCopia = null;
        doc.DuplicadoDe = null;
        doc.FechaActualizacion = Ahora();
        LimpiarDatosDeIndexacion(doc);
        await repositorio.GuardarDocumentoAsync(doc, borrarContenidoIndexado: true, ct);
        CopiadorDocumentos.BorrarSinError(copia);
        return new Resultado(ResultadoArchivo.Baja, doc, motivo, EsNovedad: true);
    }

    private static bool SinCambiosAparentes(Documento d, ActividadOrigen act, long tamano, DateTime fechaOrigen, Dictionary<int, Documento> documentos)
    {
        if (d.RutaPdfSitio != act.RutaPdf || d.TamanoBytes != tamano || d.FechaModificacionOrigen != fechaOrigen)
            return false;

        return d.Estado switch
        {
            EstadoDocumento.Pendiente or EstadoDocumento.Indexado => File.Exists(d.RutaCopia),
            // Un PDF que fallo por su contenido sigue igual mientras no cambie (no se reintenta en cada corrida).
            EstadoDocumento.Error => d.ErrorIndexacion && File.Exists(d.RutaCopia),
            // Un duplicado sigue siendolo mientras el original exista y tenga contenido propio.
            EstadoDocumento.Duplicado => documentos.Values.Any(o => o.DocumentoId == d.DuplicadoDe && o.TieneContenidoPropio),
            _ => false
        };
    }

    private static void ActualizarDatosActividad(Documento d, ActividadOrigen act, string nombre)
    {
        d.IdInv = act.IdInv;
        d.TipoActividad = act.TipoActividad;
        d.FechaActividad = act.Fecha;
        d.RutaPdfSitio = act.RutaPdf;
        d.NombreArchivo = nombre;
    }

    private static void LimpiarDatosDeIndexacion(Documento d)
    {
        d.Idioma = null;
        d.TotalPaginas = null;
        d.TotalChunks = null;
        d.ModeloEmbedding = null;
        d.FechaIndexacion = null;
        d.ErrorIndexacion = false;
    }

    private static Documento NuevoDocumento(ActividadOrigen act, DateTime ahora) => new()
    {
        DocumentoId = Guid.CreateVersion7(),
        IdAct = act.IdAct,
        IdInv = act.IdInv,
        Version = 1,
        FechaAlta = ahora,
        FechaActualizacion = ahora
    };

    private static string NombreDe(string rutaPdf) => Path.GetFileName(rutaPdf.Replace('\\', '/').Split('/')[^1]);

    /// <summary>PostgreSQL guarda microsegundos; .NET usa ticks de 100 ns. Sin truncar, la comparacion fallaria siempre.</summary>
    public static DateTime TruncarAMicrosegundos(DateTime d) =>
        new(d.Ticks - d.Ticks % 10, DateTimeKind.Utc);

    private DateTime Ahora() => TruncarAMicrosegundos(reloj.GetUtcNow().UtcDateTime);

    private void LimpiarTemporales()
    {
        foreach (var f in Directory.EnumerateFiles(_op.CarpetaTemporal, "*.tmp"))
            CopiadorDocumentos.BorrarSinError(f);
    }

    private async Task GuardarCorridaAsync(Corrida corrida)
    {
        if (corrida.Modo == ModoCorrida.Vigilancia && !corrida.TieneNovedades) return;
        try
        {
            await repositorio.GuardarCorridaAsync(corrida, CancellationToken.None);
        }
        catch (Exception e)
        {
            log.LogError(e, "No se pudo registrar la corrida en la base.");
        }
    }

    /// <summary>El reporte es informativo: si falla (base caida, disco lleno) se avisa en el log y la corrida no cambia de estado.</summary>
    private async Task EscribirReporteAsync(Corrida corrida)
    {
        try
        {
            EstadoIndice? indice = null;
            try
            {
                indice = await repositorio.ObtenerEstadoAsync(0, CancellationToken.None);
            }
            catch (Exception e)
            {
                log.LogWarning("El reporte sale sin el estado del indice: {Mensaje}", e.Message);
            }

            var zona = reloj.LocalTimeZone;
            var inicioLocal = TimeZoneInfo.ConvertTimeFromUtc(corrida.Inicio, zona);
            var ruta = new EscritorReportes(_op.CarpetaReportes).EscribirCorrida(inicioLocal, Reporte.DeCorrida(corrida, indice, zona));
            log.LogInformation("Reporte: {Ruta}", ruta);
        }
        catch (Exception e)
        {
            log.LogWarning(e, "No se pudo escribir el reporte de la corrida.");
        }
    }

    private void Resumir(Corrida c)
    {
        var nivel = c.Modo == ModoCorrida.Vigilancia && !c.TieneNovedades ? LogLevel.Debug : LogLevel.Information;
        log.Log(nivel,
            "Corrida {Estado}: {Candidatos} candidatos | nuevos {Nuevos}, modificados {Modificados}, reactivados {Reactivados}, " +
            "sin cambios {SinCambios}, duplicados {Duplicados}, bajas {Bajas}, en uso {EnUso}, ignorados {Ignorados}, errores {Errores} | " +
            "indexados {Indexados}, fichas actualizadas {Fichas}.",
            c.Estado, c.Candidatos, c.Nuevos, c.Modificados, c.Reactivados, c.SinCambios, c.Duplicados, c.Bajas, c.EnUso, c.Ignorados, c.Errores,
            c.Indexados, c.Fichas);
    }

    private sealed record Resultado(ResultadoArchivo Tipo, Documento? Documento, string? Motivo, bool EsNovedad);
}
