using System.Net;
using System.Text;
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
        s = RepararDobleCodificacion(WebUtility.HtmlDecode(s)).Trim();
        return s.Length == 0 ? null : s;
    }

    private static readonly Encoding Windows1252 = CodePagesEncodingProvider.Instance.GetEncoding(1252)!;

    /// <summary>
    /// Texto UTF-8 guardado en columnas latin1 y leido de nuevo como latin1: "GÃ©NERO", "RELACIÃ³N", "Â¿QUE".
    /// Pasa en los proyectos cargados en 2025-2026. Se reparan solo las secuencias rotas (no todo el texto, porque
    /// a veces conviven con letras bien guardadas), y solo si dan un caracter UTF-8 valido.
    /// </summary>
    public static string RepararDobleCodificacion(string texto)
    {
        if (texto.IndexOf('Ã') < 0 && texto.IndexOf('Â') < 0 && texto.IndexOf('â') < 0) return texto;
        return SecuenciaDobleCodificada().Replace(texto, m =>
        {
            var decodificado = Encoding.UTF8.GetString(Windows1252.GetBytes(m.Value));
            if (decodificado.Contains('�') || decodificado.Length != 1) return m.Value;
            // El sitio pasa los titulos a mayusculas con una funcion que no conoce las tildes: "CREACIóN" -> "CREACIÓN".
            var antes = m.Index > 0 ? texto[m.Index - 1] : ' ';
            var despues = m.Index + m.Length < texto.Length ? texto[m.Index + m.Length] : ' ';
            var enMayusculas = char.IsUpper(antes) && (char.IsUpper(despues) || !char.IsLetter(despues));
            return enMayusculas ? decodificado.ToUpperInvariant() : decodificado;
        });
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

    /// <summary>
    /// Primer byte de UTF-8 (C2-DF para 2 bytes, E2 para 3 bytes) seguido de bytes de continuacion (80-BF) vistos
    /// como Windows-1252: Latin-1 A0-BF y los simbolos que Windows-1252 pone en 80-9F (€ … “ ” – — ™ etc.).
    /// </summary>
    [GeneratedRegex("[Â-ß][ -¿€‚ƒ„…†‡ˆ‰Š‹ŒŽ‘’“”•–—˜™š›œžŸ\u0081\u008D\u008F\u0090\u009D]|â[ -¿€‚ƒ„…†‡ˆ‰Š‹ŒŽ‘’“”•–—˜™š›œžŸ\u0081\u008D\u008F\u0090\u009D]{2}")]
    private static partial Regex SecuenciaDobleCodificada();
}
