using System.Diagnostics;
using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;

namespace Academia.Ingestion.Extraccion;

/// <summary>
/// Control de calidad del Paso 2: extrae cada PDF de una carpeta y escribe, para revisarlo a ojo,
/// un .txt por documento (bloques etiquetados por pagina) y un resumen.csv con metricas y advertencias.
/// No escribe en la base.
/// </summary>
public sealed class RevisionExtraccion(IExtractorTexto extractor, ILogger<RevisionExtraccion> log)
{
    public int Ejecutar(string carpetaPdfs, string carpetaSalida, string? filtro, CancellationToken ct)
    {
        Directory.CreateDirectory(carpetaSalida);
        var archivos = Directory.EnumerateFiles(carpetaPdfs, "*.pdf")
            .Where(f => string.IsNullOrEmpty(filtro) || Path.GetFileName(f).Contains(filtro, StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .ToList();
        log.LogInformation("Revisando la extraccion de {Cantidad} PDF de {Carpeta}...", archivos.Count, carpetaPdfs);

        var csv = new StringBuilder();
        csv.AppendLine("archivo;paginas;paginas_vacias;caracteres;idioma;tamano_cuerpo;titulos;bloques_indice;bloques_bibliografia;encabezados_eliminados;datos_enmascarados;segundos;advertencias");
        var errores = 0;
        var conAdvertencias = 0;

        foreach (var archivo in archivos)
        {
            ct.ThrowIfCancellationRequested();
            var nombre = Path.GetFileNameWithoutExtension(archivo);
            var reloj = Stopwatch.StartNew();
            try
            {
                var doc = extractor.Extraer(archivo, ct);
                reloj.Stop();
                File.WriteAllText(Path.Combine(carpetaSalida, nombre + ".txt"), Describir(nombre, doc, reloj.Elapsed), Encoding.UTF8);

                var bloques = doc.Paginas.SelectMany(p => p.Bloques).ToList();
                csv.AppendLine(string.Join(';',
                    nombre,
                    doc.Paginas.Count,
                    doc.PaginasVacias,
                    doc.Paginas.Sum(p => p.Caracteres),
                    doc.Idioma,
                    doc.TamanoCuerpo.ToString("0.0", CultureInfo.InvariantCulture),
                    bloques.Count(b => b.Tipo == TipoBloque.Titulo),
                    bloques.Count(b => b.Tipo == TipoBloque.Indice),
                    bloques.Count(b => b.Tipo == TipoBloque.Bibliografia),
                    doc.EncabezadosEliminados.Count,
                    doc.DatosEnmascarados,
                    reloj.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture),
                    Csv(string.Join(" | ", doc.MotivoError is { } m ? [$"ERROR: {m}", .. doc.Advertencias] : doc.Advertencias))));

                if (doc.SinTexto)
                {
                    errores++;
                    log.LogError("{Archivo}: {Motivo}", nombre, DocumentoExtraido.MotivoSinTexto);
                }
                else if (doc.RequiereRevision)
                {
                    conAdvertencias++;
                    log.LogWarning("{Archivo}: {Advertencias}", nombre, string.Join(" | ", doc.Advertencias));
                }
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                errores++;
                csv.AppendLine($"{nombre};;;;;;;;;;;;{Csv("ERROR: " + e.Message)}");
                log.LogError("{Archivo}: no se pudo extraer: {Mensaje}", nombre, e.Message);
            }
        }

        var rutaCsv = Path.Combine(carpetaSalida, "resumen.csv");
        File.WriteAllText(rutaCsv, csv.ToString(), new UTF8Encoding(true)); // BOM: Excel lo abre con acentos
        log.LogInformation("Revision terminada: {Total} PDF, {Advertencias} con advertencias, {Errores} con error. Resumen: {Csv}",
            archivos.Count, conAdvertencias, errores, rutaCsv);
        return errores;
    }

    private static string Describir(string nombre, DocumentoExtraido doc, TimeSpan duracion)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Documento: {nombre}");
        sb.AppendLine($"Paginas: {doc.Paginas.Count} (vacias: {doc.PaginasVacias}) | Idioma: {doc.Idioma} | Cuerpo: {doc.TamanoCuerpo:0.0} pt | {duracion.TotalSeconds:0.0} s");
        if (doc.MotivoError is { } motivo) sb.AppendLine("ERROR: " + motivo);
        sb.AppendLine("Advertencias: " + (doc.Advertencias.Count == 0 ? "ninguna" : string.Join(" | ", doc.Advertencias)));
        sb.AppendLine($"Datos personales enmascarados: {doc.DatosEnmascarados}");
        sb.AppendLine("Encabezados/pies eliminados: " + (doc.EncabezadosEliminados.Count == 0 ? "ninguno" : string.Join(" | ", doc.EncabezadosEliminados)));
        foreach (var p in doc.Paginas)
        {
            sb.AppendLine();
            sb.AppendLine($"===================== Pagina {p.Numero} =====================");
            foreach (var b in p.Bloques)
            {
                var etiqueta = b.Tipo switch
                {
                    TipoBloque.Titulo => $"[TITULO {b.Nivel}] ",
                    TipoBloque.Indice => "[INDICE] ",
                    TipoBloque.Bibliografia => "[BIBLIO] ",
                    _ => ""
                };
                sb.AppendLine(etiqueta + b.Texto);
                sb.AppendLine();
            }
        }
        return sb.ToString();
    }

    private static string Csv(string s) => "\"" + s.Replace("\"", "\"\"") + "\"";
}
