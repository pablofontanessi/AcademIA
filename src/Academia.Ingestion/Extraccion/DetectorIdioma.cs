using System.Text.RegularExpressions;

namespace Academia.Ingestion.Extraccion;

/// <summary>
/// Detecta espanol o ingles contando palabras funcionales. Suficiente para el corpus (es/en):
/// no requiere modelos ni dependencias.
/// </summary>
public static partial class DetectorIdioma
{
    private static readonly HashSet<string> Espanol = new(StringComparer.Ordinal)
    {
        "de", "la", "que", "el", "en", "y", "los", "del", "las", "por", "con", "para", "una", "un",
        "es", "se", "su", "al", "lo", "como", "más", "pero", "sus", "este", "esta", "entre", "sobre", "también"
    };

    private static readonly HashSet<string> Ingles = new(StringComparer.Ordinal)
    {
        "the", "of", "and", "to", "in", "is", "that", "for", "with", "as", "on", "by", "this", "are",
        "be", "from", "or", "which", "an", "it", "was", "were", "their", "these", "has", "have", "not", "at"
    };

    /// <summary>"es" o "en". Ante la duda (texto escaso o empate), "es".</summary>
    public static string Detectar(string texto)
    {
        int es = 0, en = 0;
        foreach (Match m in Palabras().Matches(texto.ToLowerInvariant()))
        {
            if (Espanol.Contains(m.Value)) es++;
            if (Ingles.Contains(m.Value)) en++;
        }
        return en > es * 1.5 && en >= 20 ? "en" : "es";
    }

    [GeneratedRegex(@"\p{L}+")]
    private static partial Regex Palabras();
}
