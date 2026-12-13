using System.Diagnostics;
using System.Text;
using Academia.Domain;
using Academia.Ingestion.Extraccion;
using Academia.Ingestion.Fragmentacion;
using Microsoft.Extensions.Logging;

namespace Academia.Ingestion.Embeddings;

/// <summary>
/// Prueba de la busqueda semantica antes de tocar la base: extrae y fragmenta los informes (Pasos 2 y 3), calcula los
/// vectores (Paso 4, con cache) y muestra, para cada consulta, los fragmentos y proyectos mas cercanos con su enlace.
/// Tambien mide la velocidad real del modelo sobre los fragmentos. No escribe en la base.
/// </summary>
public sealed class PruebaBusqueda(
    IExtractorTexto extractor,
    Fragmentador fragmentador,
    IContadorTokens tokens,
    IGeneradorEmbeddings generador,
    TimeProvider reloj,
    ILogger<PruebaBusqueda> log)
{
    private sealed record Candidato(Fragmento Fragmento, Proyecto Proyecto, Documento? Documento);

    /// <param name="maxDocumentos">Cuantos informes usar (0 = todos). Las fichas se usan siempre.</param>
    /// <param name="proyectosConInforme">Proyectos con informe final activo (todos, no solo los seleccionados).</param>
    public void Ejecutar(IReadOnlyList<Documento> documentos, IReadOnlyList<Proyecto> proyectos, IReadOnlySet<int> proyectosConInforme, IReadOnlyList<string> consultas,
        int maxDocumentos, CacheEmbeddings cache, string carpetaSalida, CancellationToken ct)
    {
        var seleccion = documentos.Where(d => d.RutaCopia is not null && d.Proyecto is not null).OrderBy(d => d.IdAct).ToList();
        if (maxDocumentos > 0) seleccion = seleccion.Take(maxDocumentos).ToList();

        // Pasos 2 y 3.
        var candidatos = new List<Candidato>();
        var cronometro = Stopwatch.StartNew();
        foreach (var doc in seleccion)
        {
            ct.ThrowIfCancellationRequested();
            var extraido = extractor.Extraer(doc.RutaCopia!, ct);
            if (extraido.SinTexto) continue;
            foreach (var f in fragmentador.Fragmentar(extraido, ContextoDocumento.Desde(doc.Proyecto!)).Fragmentos)
                candidatos.Add(new Candidato(f, doc.Proyecto!, doc));
        }
        var hoy = DateOnly.FromDateTime(reloj.GetLocalNow().Date);
        foreach (var p in proyectos.Where(p => p.Vigente))
            candidatos.Add(new Candidato(FichaProyecto.Construir(p, proyectosConInforme.Contains(p.IdInv), hoy, tokens), p, null));
        log.LogInformation("{Informes} informes y {Fichas} fichas: {Total} textos a vectorizar (extraccion y fragmentacion en {Segundos:0} s).",
            seleccion.Count, candidatos.Count(c => c.Fragmento.Tipo == TipoChunk.Ficha), candidatos.Count, cronometro.Elapsed.TotalSeconds);

        // Paso 4, con cache.
        var textos = candidatos.Select(c => c.Fragmento.TextoParaEmbedding).ToList();
        var enCache = cache.Cantidad;
        cronometro.Restart();
        var vectores = cache.Obtener(generador, textos, ct, (hechos, total) =>
        {
            var porTexto = cronometro.Elapsed.TotalSeconds / hechos;
            log.LogInformation("Vectores: {Hechos}/{Total} ({PorTexto:0.00} s por texto, faltan ~{Minutos:0} min)",
                hechos, total, porTexto, porTexto * (total - hechos) / 60);
        });
        var calculados = cache.Cantidad - enCache;
        if (calculados > 0)
            log.LogInformation("Se calcularon {Calculados} vectores en {Minutos:0.0} min ({PorTexto:0.00} s por texto). Cache: {Cache} vectores.",
                calculados, cronometro.Elapsed.TotalMinutes, cronometro.Elapsed.TotalSeconds / calculados, cache.Cantidad);

        // Consultas.
        var sb = new StringBuilder();
        var vectoresConsulta = generador.Generar(consultas, ct);
        for (var c = 0; c < consultas.Count; c++)
        {
            var puntajes = candidatos.Select((x, i) => (Candidato: x, Puntaje: GeneradorEmbeddingsBgeM3.Similitud(vectoresConsulta[c], vectores[i])))
                .OrderByDescending(x => x.Puntaje)
                .ToList();

            sb.AppendLine($"===================== Consulta: {consultas[c]} =====================");
            sb.AppendLine("Proyectos más cercanos (mejor puntaje de cada uno):");
            foreach (var g in puntajes.GroupBy(x => x.Candidato.Proyecto.IdInv).Take(5))
            {
                var mejor = g.First();
                sb.AppendLine($"  {mejor.Puntaje:0.000}  [{mejor.Candidato.Proyecto.IdInv}] {mejor.Candidato.Proyecto.Titulo}");
            }
            sb.AppendLine();
            sb.AppendLine("Fragmentos más cercanos:");
            foreach (var (cand, puntaje) in puntajes.Take(8))
            {
                var f = cand.Fragmento;
                var donde = f.Tipo == TipoChunk.Ficha
                    ? "ficha del proyecto"
                    : $"{f.Seccion ?? "(sin sección)"} | págs. {f.PaginaInicio}-{f.PaginaFin}";
                sb.AppendLine($"  {puntaje:0.000}  [{cand.Proyecto.IdInv}] {Recortar(cand.Proyecto.Titulo, 80)}");
                sb.AppendLine($"         {donde}");
                if (cand.Documento is not null)
                    sb.AppendLine($"         {EnlacesPdf.Construir(EnlacesPdf.UrlBasePorDefecto, cand.Documento, f.PaginaInicio)}");
                sb.AppendLine($"         \"{Recortar(f.Texto, 220)}\"");
            }
            sb.AppendLine();
        }

        Directory.CreateDirectory(carpetaSalida);
        var ruta = Path.Combine(carpetaSalida, "resultados.txt");
        File.WriteAllText(ruta, sb.ToString(), Encoding.UTF8);
        Console.WriteLine();
        Console.WriteLine(sb.ToString());
        log.LogInformation("Resultados en {Ruta}", ruta);
    }

    private static string Recortar(string texto, int maximo)
    {
        var t = texto.ReplaceLineEndings(" ");
        return t.Length <= maximo ? t : t[..(maximo - 1)].TrimEnd() + "…";
    }
}
