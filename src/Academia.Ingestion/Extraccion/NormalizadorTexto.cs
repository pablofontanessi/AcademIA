using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Academia.Ingestion.Extraccion;

/// <summary>Normalizacion a nivel de caracteres del texto extraido de los PDF.</summary>
public static partial class NormalizadorTexto
{
    private static readonly Dictionary<char, string> Reemplazos = new()
    {
        ['ﬀ'] = "ff", ['ﬁ'] = "fi", ['ﬂ'] = "fl", ['ﬃ'] = "ffi", ['ﬄ'] = "ffl",
        ['ﬅ'] = "st", ['ﬆ'] = "st",
        [' '] = " ", [' '] = " ", [' '] = " ", [' '] = " ", ['　'] = " ",
        ['­'] = "", ['​'] = "", ['‌'] = "", ['‍'] = "", ['﻿'] = "", ['⁠'] = "",
        ['\t'] = " ",
    };

    /// <summary>Ligaduras, espacios raros, caracteres invisibles y de control, Unicode NFC, espacios colapsados.</summary>
    public static string Normalizar(string texto)
    {
        if (string.IsNullOrEmpty(texto)) return "";
        var sb = new StringBuilder(texto.Length);
        foreach (var c in texto.Normalize(NormalizationForm.FormC))
        {
            if (Reemplazos.TryGetValue(c, out var r)) { sb.Append(r); continue; }
            if (c is >= ' ' and <= ' ') { sb.Append(' '); continue; }
            if (c == '\n') { sb.Append('\n'); continue; }
            var cat = CharUnicodeInfo.GetUnicodeCategory(c);
            if (cat is UnicodeCategory.Control or UnicodeCategory.PrivateUse or UnicodeCategory.Surrogate) continue;
            sb.Append(c);
        }
        return Espacios().Replace(sb.ToString(), " ").Trim();
    }

    /// <summary>
    /// Une las lineas de un parrafo. Una palabra cortada con guion al final de linea ("inves-" + "tigacion")
    /// se reconstruye solo si la linea siguiente empieza en minuscula.
    /// </summary>
    public static string UnirLineas(IEnumerable<string> lineas)
    {
        var sb = new StringBuilder();
        foreach (var crudo in lineas)
        {
            var linea = crudo.Trim();
            if (linea.Length == 0) continue;
            if (sb.Length == 0) { sb.Append(linea); continue; }

            var ultimo = sb[^1];
            var anterior = sb.Length >= 2 ? sb[^2] : ' ';
            var cortada = (ultimo is '-' or '­' or '‐') && char.IsLetter(anterior) && char.IsLower(linea[0]);
            if (cortada) sb.Length--;
            else sb.Append(' ');
            sb.Append(linea);
        }
        return sb.ToString();
    }

    /// <summary>Proporcion de caracteres sospechosos: reemplazo (U+FFFD), uso privado o control.</summary>
    public static double ProporcionRaros(string textoCrudo)
    {
        if (textoCrudo.Length == 0) return 0;
        var raros = 0;
        var total = 0;
        foreach (var c in textoCrudo)
        {
            if (char.IsWhiteSpace(c)) continue;
            total++;
            var cat = CharUnicodeInfo.GetUnicodeCategory(c);
            if (c == '�' || cat is UnicodeCategory.PrivateUse or UnicodeCategory.Control or UnicodeCategory.OtherNotAssigned) raros++;
        }
        return total == 0 ? 0 : (double)raros / total;
    }

    /// <summary>Cantidad de secuencias tipicas de UTF-8 leido como Latin-1 ("Ã³", "Ã±").</summary>
    public static int SecuenciasMojibake(string texto) => Mojibake().Count(texto);

    [GeneratedRegex(@"[ ]{2,}")]
    private static partial Regex Espacios();

    [GeneratedRegex("Ã[\u0080-¿]|Ã[¡-¿]|â€")]
    private static partial Regex Mojibake();
}
