namespace Academia.Ingestion;

/// <summary>Seccion "Ingesta" de appsettings.json.</summary>
public sealed class OpcionesIngesta
{
    public const string Seccion = "Ingesta";

    /// <summary>
    /// Carpeta "investigacion" del sitio PHP (la que contiene /pdf). Las rutas de
    /// <c>actividades.ruta_pdf</c> (ej. "/pdf/x.pdf") se resuelven contra esta carpeta.
    /// Solo se lee: el ingestor nunca escribe ni mueve nada dentro del sitio.
    /// </summary>
    public string RaizSitio { get; set; } = "";

    /// <summary>Carpeta propia del ingestor: copias de los PDF, temporales, bloqueo y logs.</summary>
    public string CarpetaDatos { get; set; } = @"C:\AcademIA\datos";

    /// <summary>Valores de <c>actividades.actividad</c> cuyos archivos se indexan. Vacio = ["FINALIZACION"].</summary>
    public string[] TiposActividadIndexables { get; set; } = [];

    /// <summary>Extensiones aceptadas. Vacio = [".pdf"]. Los .doc/.docx se ignoran en el piloto.</summary>
    public string[] ExtensionesPermitidas { get; set; } = [];

    /// <summary>Cada cuantos segundos consulta MySQL el modo --vigilar.</summary>
    public int IntervaloVigilanciaSegundos { get; set; } = 120;

    /// <summary>Un archivo modificado hace menos de estos segundos se considera "en copia" y se deja para la proxima corrida.</summary>
    public int SegundosEstabilidadArchivo { get; set; } = 10;

    /// <summary>
    /// Maximo de documentos a indexar por corrida (0 = sin limite). Sirve para probar con pocos documentos o para
    /// repartir la carga inicial: los que quedan se indexan en las corridas siguientes.
    /// </summary>
    public int MaxDocumentosPorCorrida { get; set; }

    public string CarpetaDocumentos => Path.Combine(CarpetaDatos, "documentos");
    /// <summary>Vectores ya calculados (ver CacheEmbeddings).</summary>
    public string RutaCacheEmbeddings => Path.Combine(CarpetaDatos, "embeddings", "cache-bge-m3.bin");
    public string CarpetaTemporal => Path.Combine(CarpetaDatos, "tmp");
    public string CarpetaLogs => Path.Combine(CarpetaDatos, "logs");
    /// <summary>Reportes de las corridas y del estado del indice (Paso 6).</summary>
    public string CarpetaReportes => Path.Combine(CarpetaDatos, "reportes");
    public string RutaBloqueo => Path.Combine(CarpetaDatos, ".ingesta.lock");

    public IReadOnlyList<string> TiposEfectivos =>
        TiposActividadIndexables.Length > 0
            ? TiposActividadIndexables.Select(t => t.Trim().ToUpperInvariant()).Distinct().ToArray()
            : ["FINALIZACION"];

    public IReadOnlyList<string> ExtensionesEfectivas =>
        ExtensionesPermitidas.Length > 0
            ? ExtensionesPermitidas.Select(e => e.StartsWith('.') ? e.ToLowerInvariant() : "." + e.ToLowerInvariant()).Distinct().ToArray()
            : [".pdf"];

    /// <summary>Devuelve los problemas de configuracion (vacio si es valida).</summary>
    public IReadOnlyList<string> Validar()
    {
        var errores = new List<string>();
        if (string.IsNullOrWhiteSpace(RaizSitio))
            errores.Add("Falta Ingesta:RaizSitio (carpeta 'investigacion' del sitio PHP).");
        else if (!Directory.Exists(RaizSitio))
            errores.Add($"No existe la carpeta Ingesta:RaizSitio: {RaizSitio}");
        if (string.IsNullOrWhiteSpace(CarpetaDatos))
            errores.Add("Falta Ingesta:CarpetaDatos.");
        else if (!string.IsNullOrWhiteSpace(RaizSitio) && EstaDentro(CarpetaDatos, RaizSitio))
            errores.Add("Ingesta:CarpetaDatos no puede estar dentro del sitio PHP (el ingestor no escribe en el sitio).");
        if (IntervaloVigilanciaSegundos < 10)
            errores.Add("Ingesta:IntervaloVigilanciaSegundos debe ser al menos 10.");
        if (MaxDocumentosPorCorrida < 0)
            errores.Add("Ingesta:MaxDocumentosPorCorrida no puede ser negativo (0 = sin limite).");
        if (SegundosEstabilidadArchivo < 0)
            errores.Add("Ingesta:SegundosEstabilidadArchivo no puede ser negativo.");
        return errores;
    }

    private static bool EstaDentro(string ruta, string carpeta)
    {
        var r = Path.GetFullPath(ruta).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var c = Path.GetFullPath(carpeta).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return r.StartsWith(c, StringComparison.OrdinalIgnoreCase);
    }
}
