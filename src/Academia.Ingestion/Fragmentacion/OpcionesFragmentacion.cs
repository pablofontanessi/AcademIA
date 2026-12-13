namespace Academia.Ingestion.Fragmentacion;

/// <summary>Configuracion del Paso 3 (seccion "Fragmentacion" de appsettings.json).</summary>
public sealed class OpcionesFragmentacion
{
    public const string Seccion = "Fragmentacion";

    /// <summary>Tamano buscado de cada fragmento, en tokens del modelo (sin contar el encabezado de contexto).</summary>
    public int TokensObjetivo { get; set; } = 400;

    /// <summary>Tokens del final de un fragmento que se repiten al comienzo del siguiente (dentro de la misma seccion).</summary>
    public int TokensSolapamiento { get; set; } = 70;

    /// <summary>
    /// Un fragmento mas corto que esto no se cierra al empezar una seccion nueva: sigue en la siguiente.
    /// El ultimo fragmento del documento, si es mas corto, se une al anterior.
    /// </summary>
    public int TokensMinimos { get; set; } = 80;

    /// <summary>Una oracion mas larga que esto (tablas volcadas como texto) se corta por palabras.</summary>
    public int TokensMaximosOracion { get; set; } = 300;
}

/// <summary>Modelo de embeddings (seccion "Modelo"). El Paso 4 agrega el resto.</summary>
public sealed class OpcionesModelo
{
    public const string Seccion = "Modelo";

    public string Nombre { get; set; } = "BAAI/bge-m3";

    /// <summary>Carpeta con los archivos del modelo (tokenizador y, en el Paso 4, el ONNX).</summary>
    public string Carpeta { get; set; } = @"C:\AcademIA\modelos\bge-m3";

    public string RutaTokenizador => Path.Combine(Carpeta, ContadorTokensBgeM3.ArchivoModelo);
}
