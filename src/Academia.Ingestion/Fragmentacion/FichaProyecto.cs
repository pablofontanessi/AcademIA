using System.Text;
using System.Text.RegularExpressions;
using Academia.Domain;
using Academia.Ingestion.Extraccion;

namespace Academia.Ingestion.Fragmentacion;

/// <summary>
/// Ficha de un proyecto armada con los metadatos de MySQL: titulo, tipo, carrera, director, integrantes, periodo,
/// estado, palabras clave y resumen. Se indexa para los 135 proyectos, tengan o no informe final, para que el chat
/// pueda responder "hay una investigacion sobre X; esta en curso y la dirige Y".
/// </summary>
public static partial class FichaProyecto
{
    public const string Seccion = "Ficha del proyecto";

    /// <param name="tieneInformeFinal">True si el proyecto tiene un informe final indexado.</param>
    /// <param name="hoy">Fecha de la corrida, para decidir si un proyecto sin informe sigue en curso.</param>
    public static Fragmento Construir(Proyecto p, bool tieneInformeFinal, DateOnly hoy, IContadorTokens tokens)
    {
        var sb = new StringBuilder();
        sb.Append("Proyecto de investigación: ").AppendLine(p.Titulo);
        if (!string.IsNullOrWhiteSpace(p.TipoProyecto)) sb.Append("Tipo de proyecto: ").AppendLine(p.TipoProyecto);
        if (p.Convocatoria is { } conv) sb.Append("Convocatoria: ").AppendLine(conv.ToString());
        if (p.Carreras.Length > 0) sb.Append("Carrera: ").AppendLine(string.Join("; ", p.Carreras));
        if (!string.IsNullOrWhiteSpace(p.Director)) sb.Append("Director: ").AppendLine(p.Director);
        if (p.Integrantes.Length > 0) sb.Append("Integrantes: ").AppendLine(string.Join("; ", p.Integrantes));
        if (Periodo(p) is { } periodo) sb.Append("Período: ").AppendLine(periodo);
        sb.Append("Estado: ").AppendLine(Estado(p, tieneInformeFinal, hoy));
        if (p.PalabrasClave.Length > 0) sb.Append("Palabras clave: ").AppendLine(string.Join("; ", p.PalabrasClave));
        if (!string.IsNullOrWhiteSpace(p.Resumen))
            sb.Append("Resumen: ").AppendLine(EnmascaradorDatos.Enmascarar(RotuloResumen().Replace(NormalizadorTexto.Normalizar(p.Resumen), ""), out _));

        var texto = sb.ToString().TrimEnd();
        var contexto = Fragmentador.Encabezado(ContextoDocumento.Desde(p), Seccion);
        return new Fragmento(TipoChunk.Ficha, 0, contexto, texto, Seccion, null, null, tokens.Contar(texto));
    }

    /// <summary>
    /// Solo se dice "en curso" si la fecha de fin todavia no paso: sin informe y con la fecha vencida (o sin fecha)
    /// no se puede saber si termino.
    /// </summary>
    public static string Estado(Proyecto p, bool tieneInformeFinal, DateOnly hoy)
    {
        if (tieneInformeFinal) return "Finalizado, con informe final.";
        if (p.FechaFin is { } fin)
            return fin >= hoy
                ? $"En curso (finaliza en {fin:MM'/'yyyy}); todavía no tiene informe final."
                : $"Sin informe final cargado (la fecha de finalización era {fin:MM'/'yyyy}).";
        return "Sin informe final cargado.";
    }

    private static string? Periodo(Proyecto p) => (p.FechaInicio, p.FechaFin) switch
    {
        ({ } i, { } f) => $"{i:MM'/'yyyy} a {f:MM'/'yyyy}",
        ({ } i, null) => $"desde {i:MM'/'yyyy}",
        (null, { } f) => $"hasta {f:MM'/'yyyy}",
        _ => null
    };

    /// <summary>Muchos resumenes empiezan con "Resumen:" o "Abstract:": se quita para no repetir el rotulo.</summary>
    [GeneratedRegex(@"^\s*(resumen|abstract)\s*[:.\-–]?\s*", RegexOptions.IgnoreCase)]
    private static partial Regex RotuloResumen();
}