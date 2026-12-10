using System.Text;

namespace Academia.Ingestion;

/// <summary>Una ruta de la base apunta fuera de la carpeta del sitio (ej. "/pdf/../../x").</summary>
public sealed class RutaFueraDelSitioException(string ruta)
    : Exception($"La ruta '{ruta}' apunta fuera de la carpeta del sitio.");

/// <summary>
/// Traduce <c>actividades.ruta_pdf</c> ("/pdf/nombre.pdf") a la ruta fisica dentro del sitio.
/// Tolera las diferencias de codificacion que hay entre la base y el disco: nombres guardados con
/// mojibake (UTF-8 leido como Windows-1252, ej. "INICIACIÃ“N") y acentos compuestos vs. descompuestos.
/// </summary>
public sealed class ResolvedorRutas
{
    private static readonly Encoding Windows1252;
    private readonly string _raiz;

    static ResolvedorRutas()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        Windows1252 = Encoding.GetEncoding(1252, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
    }

    public ResolvedorRutas(string raizSitio)
    {
        _raiz = Path.GetFullPath(raizSitio).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
    }

    /// <summary>Devuelve la ruta fisica existente o null si no se encuentra el archivo.</summary>
    /// <exception cref="RutaFueraDelSitioException">Si la ruta escapa de la carpeta del sitio.</exception>
    public string? Resolver(string rutaSitio)
    {
        var relativa = rutaSitio.Trim().Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar);
        var completa = Path.GetFullPath(Path.Combine(_raiz, relativa));
        if (!completa.StartsWith(_raiz, StringComparison.OrdinalIgnoreCase))
            throw new RutaFueraDelSitioException(rutaSitio);

        if (File.Exists(completa)) return completa;

        var carpeta = Path.GetDirectoryName(completa)!;
        if (!Directory.Exists(carpeta)) return null;

        foreach (var nombre in VariantesDeNombre(Path.GetFileName(completa)))
        {
            var candidata = Path.Combine(carpeta, nombre);
            if (File.Exists(candidata)) return candidata;
        }
        return null;
    }

    /// <summary>Variantes de codificacion de un nombre de archivo (sin el original).</summary>
    public static IEnumerable<string> VariantesDeNombre(string nombre)
    {
        var vistas = new HashSet<string>(StringComparer.Ordinal) { nombre };
        foreach (var forma in new[] { nombre.Normalize(NormalizationForm.FormC), nombre.Normalize(NormalizationForm.FormD) })
        {
            foreach (var v in new[] { forma, AMojibake(forma), DesdeMojibake(forma) })
            {
                if (v is not null && vistas.Add(v)) yield return v;
            }
        }
    }

    /// <summary>"INICIACIÓN" -> "INICIACIÃ“N" (bytes UTF-8 interpretados como Windows-1252).</summary>
    private static string? AMojibake(string s)
    {
        try { return Windows1252.GetString(Encoding.UTF8.GetBytes(s)); }
        catch (DecoderFallbackException) { return null; }
    }

    /// <summary>"INICIACIÃ“N" -> "INICIACIÓN".</summary>
    private static string? DesdeMojibake(string s)
    {
        try
        {
            var bytes = Windows1252.GetBytes(s);
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
        }
        catch (Exception e) when (e is EncoderFallbackException or DecoderFallbackException or ArgumentException)
        {
            return null;
        }
    }
}
