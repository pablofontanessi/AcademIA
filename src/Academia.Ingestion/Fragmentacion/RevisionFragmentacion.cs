using System.Diagnostics;
using System.Globalization;
using System.Text;
using Academia.Domain;
using Academia.Ingestion.Extraccion;
using Microsoft.Extensions.Logging;

namespace Academia.Ingestion.Fragmentacion;

/// <summary>
/// Control de calidad del Paso 3: extrae y fragmenta cada informe, y escribe para revisarlo a ojo un .txt por
/// documento (fragmentos con su encabezado y paginas), fichas.txt (una ficha por proyecto) y resumen.csv.
/// No escribe en la base.
/// </summary>
public sealed class RevisionFragmentacion(
    IExtractorTexto extractor,
    Fragmentador fragmentador,
    IContadorTokens tokens,
    TimeProvider reloj,
    ILogger<RevisionFragmentacion> log)
{
    /// <param name="documentos">Documentos activos (pendientes o indexados) con su proyecto cargado.</param>
    /// <param name="proyectos">Todos los proyectos, para las fichas.</param>
    public int Ejecutar(IReadOnlyList<Documento> documentos, IReadOnlyList<Proyecto> proyectos, string carpetaSalida,
        string? filtro, CancellationToken ct)
    {
        Directory.CreateDirectory(carpetaSalida);
        var seleccion = documentos
            .Where(d => d.RutaCopia is not null && d.Proyecto is not null)
            .Where(d => string.IsNullOrEmpty(filtro) || Path.GetFileName(d.RutaCopia!).Contains(filtro, StringComparison.OrdinalIgnoreCase))
            .OrderBy(d => d.IdAct)
            .ToList();
        log.LogInformation("Fragmentando {Cantidad} informes...", seleccion.Count);

        var csv = new StringBuilder();
        csv.AppendLine("archivo;id_inv;paginas;fragmentos;tokens_promedio;tokens_min;tokens_max;descartados;sin_seccion;segundos;error");
        var errores = 0;
        var totalFragmentos = 0;

        foreach (var doc in seleccion)
        {
            ct.ThrowIfCancellationRequested();
            var nombre = Path.GetFileNameWithoutExtension(doc.RutaCopia!);
            var cronometro = Stopwatch.StartNew();
            try
            {
                var extraido = extractor.Extraer(doc.RutaCopia!, ct);
                if (extraido.MotivoError is { } motivo)
                {
                    errores++;
                    csv.AppendLine($"{nombre};{doc.IdInv};{extraido.Paginas.Count};;;;;;;;{Csv(motivo)}");
                    continue;
                }
                var resultado = fragmentador.Fragmentar(extraido, ContextoDocumento.Desde(doc.Proyecto!));
                cronometro.Stop();
                File.WriteAllText(Path.Combine(carpetaSalida, nombre + ".txt"), Describir(nombre, resultado), Encoding.UTF8);

                var f = resultado.Fragmentos;
                totalFragmentos += f.Count;
                csv.AppendLine(string.Join(';',
                    nombre,
                    doc.IdInv,
                    extraido.Paginas.Count,
                    f.Count,
                    f.Count == 0 ? 0 : (int)f.Average(x => x.Tokens),
                    f.Count == 0 ? 0 : f.Min(x => x.Tokens),
                    f.Count == 0 ? 0 : f.Max(x => x.Tokens),
                    resultado.Descartados.Count,
                    f.Count(x => x.Seccion is null),
                    cronometro.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture),
                    ""));
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                errores++;
                csv.AppendLine($"{nombre};{doc.IdInv};;;;;;;;;{Csv("ERROR: " + e.Message)}");
                log.LogError("{Archivo}: no se pudo fragmentar: {Mensaje}", nombre, e.Message);
            }
        }

        var conInforme = documentos.Where(d => d.Estado is EstadoDocumento.Pendiente or EstadoDocumento.Indexado)
            .Select(d => d.IdInv).ToHashSet();
        var hoy = DateOnly.FromDateTime(reloj.GetLocalNow().Date);
        var fichas = proyectos.Where(p => p.Vigente).OrderBy(p => p.IdInv)
            .Select(p => (Proyecto: p, Ficha: FichaProyecto.Construir(p, conInforme.Contains(p.IdInv), hoy, tokens)))
            .ToList();
        File.WriteAllText(Path.Combine(carpetaSalida, "fichas.txt"), DescribirFichas(fichas), Encoding.UTF8);

        var rutaCsv = Path.Combine(carpetaSalida, "resumen.csv");
        File.WriteAllText(rutaCsv, csv.ToString(), new UTF8Encoding(true));
        log.LogInformation(
            "Revision terminada: {Fragmentos} fragmentos de {Informes} informes, {Fichas} fichas (tokens: promedio {Promedio}, max {Maximo}), {Errores} con error. Resumen: {Csv}",
            totalFragmentos, seleccion.Count, fichas.Count,
            fichas.Count == 0 ? 0 : (int)fichas.Average(f => f.Ficha.Tokens),
            fichas.Count == 0 ? 0 : fichas.Max(f => f.Ficha.Tokens),
            errores, rutaCsv);
        return errores;
    }

    private static string Describir(string nombre, DocumentoFragmentado resultado)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Documento: {nombre} | {resultado.Fragmentos.Count} fragmentos | {resultado.Descartados.Count} descartados");
        foreach (var f in resultado.Fragmentos)
        {
            sb.AppendLine();
            sb.AppendLine($"===================== Fragmento {f.Indice} | págs. {f.PaginaInicio}-{f.PaginaFin} | {f.Tokens} tokens =====================");
            sb.AppendLine(f.Contexto);
            sb.AppendLine("---");
            sb.AppendLine(f.Texto);
        }
        if (resultado.Descartados.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("===================== Descartados =====================");
            foreach (var d in resultado.Descartados) sb.AppendLine("- " + d);
        }
        return sb.ToString();
    }

    private static string DescribirFichas(List<(Proyecto Proyecto, Fragmento Ficha)> fichas)
    {
        var sb = new StringBuilder();
        foreach (var (p, f) in fichas)
        {
            sb.AppendLine($"===================== Proyecto {p.IdInv} | {f.Tokens} tokens =====================");
            sb.AppendLine(f.Contexto);
            sb.AppendLine("---");
            sb.AppendLine(f.Texto);
            sb.AppendLine();
        }
        return sb.ToString();
    }

    private static string Csv(string s) => "\"" + s.Replace("\"", "\"\"") + "\"";
}
