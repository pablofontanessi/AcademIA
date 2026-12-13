using System.Net;
using System.Text.RegularExpressions;

namespace Academia.Infrastructure.Origen;

/// <summary>Limpieza de los datos tal como vienen de la base MySQL del sitio.</summary>
public static partial class NormalizadorOrigen
{
    /// <summary>Recorta, decodifica entidades HTML, quita caracteres nulos; vacio -> null.</summary>
    public static string? Texto(string? valor)
    {
        if (valor is null) return null;
        // Entidades de eñe y acentos sin ';' o en mayusculas ("&Ntilde", "A&NTILDEO", "&NtildeANZA"): el sitio las
        // guardo asi en programas y en algunos titulos. La mayuscula de la primera letra decide la del resultado.
        var s = EntidadSinPuntoYComa().Replace(valor.Replace("\0", ""), m =>
        {
            var letra = m.Groups["letra"].Value[0];
            var conMarca = m.Groups["tipo"].Value.ToLowerInvariant() switch
            {
                "tilde" when char.ToLowerInvariant(letra) == 'n' => "ñ",
                "acute" => char.ToLowerInvariant(letra) switch { 'a' => "á", 'e' => "é", 'i' => "í", 'o' => "ó", 'u' => "ú", _ => null },
                "uml" when char.ToLowerInvariant(letra) == 'u' => "ü",
                _ => null
            };
            if (conMarca is null) return m.Value;
            return char.IsUpper(letra) ? conMarca.ToUpperInvariant() : conMarca;
        });
        s = WebUtility.HtmlDecode(s).Trim();
        return s.Length == 0 ? null : s;
    }

    /// <summary>Texto de una linea: ademas colapsa espacios y saltos.</summary>
    public static string? Linea(string? valor)
    {
        var s = Texto(valor);
        return s is null ? null : Espacios().Replace(s, " ");
    }

    /// <summary>"GONZALEZ VERHEUST," + "MARIA CRISTINA" -> "GONZALEZ VERHEUST, MARIA CRISTINA".</summary>
    public static string? Persona(string? apellido, string? nombre)
    {
        var a = Linea(apellido)?.Trim(',', ' ');
        var n = Linea(nombre)?.Trim(',', ' ');
        if (string.IsNullOrEmpty(a)) return string.IsNullOrEmpty(n) ? null : n;
        return string.IsNullOrEmpty(n) ? a : $"{a}, {n}";
    }

    /// <summary>Fechas "0000-00-00" (convertidas a DateTime.MinValue por el conector) -> null.</summary>
    public static DateOnly? Fecha(DateTime? valor) =>
        valor is null || valor.Value == DateTime.MinValue || valor.Value.Year < 1900
            ? null
            : DateOnly.FromDateTime(valor.Value);

    /// <summary>Codigos de carrera: 0 o null significan "sin carrera".</summary>
    public static int? Codigo(object? valor) =>
        valor is null or DBNull ? null : Convert.ToInt32(valor) is var c && c > 0 ? c : null;

    /// <summary>Normaliza "/pdf/x.pdf" (barras, espacios).</summary>
    public static string RutaPdf(string valor)
    {
        var s = valor.Trim().Replace('\\', '/');
        return s.StartsWith('/') ? s : "/" + s;
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Espacios();

    [GeneratedRegex(@"&(?<letra>[a-z])(?<tipo>tilde|acute|uml);?", RegexOptions.IgnoreCase)]
    private static partial Regex EntidadSinPuntoYComa();
}
