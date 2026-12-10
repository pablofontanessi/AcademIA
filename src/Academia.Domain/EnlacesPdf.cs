namespace Academia.Domain;

/// <summary>
/// Enlaces a los PDF del sitio para las citas (Fases 2 y 3).
/// URL base definida para la demo: <c>http://localhost/investigacion</c> (WampServer sirve C:\wamp64\www).
/// Ejemplo: <c>http://localhost/investigacion/pdf/Informe%20Final.pdf#page=12</c>.
/// El parametro <c>#page=N</c> lo interpretan los visores de PDF de Chrome, Edge y Firefox.
/// </summary>
public static class EnlacesPdf
{
    public const string UrlBasePorDefecto = "http://localhost/investigacion";

    public static string Construir(string urlBase, string rutaEnSitio, int? pagina = null)
    {
        var segmentos = rutaEnSitio.Replace('\\', '/')
            .Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Select(Uri.EscapeDataString);
        var url = urlBase.TrimEnd('/') + "/" + string.Join("/", segmentos);
        return pagina is > 0 ? $"{url}#page={pagina}" : url;
    }

    /// <summary>Enlace al documento usando la ruta real del archivo (o la de la base si no se resolvio).</summary>
    public static string Construir(string urlBase, Documento documento, int? pagina = null) =>
        Construir(urlBase, documento.RutaPublica ?? documento.RutaPdfSitio, pagina);
}
