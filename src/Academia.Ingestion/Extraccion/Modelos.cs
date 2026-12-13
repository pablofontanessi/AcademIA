namespace Academia.Ingestion.Extraccion;

/// <summary>Linea de texto tal como sale del PDF, con las metricas que usa la limpieza.</summary>
/// <param name="Texto">Texto de la linea (palabras unidas por espacio).</param>
/// <param name="TamanoFuente">Mediana del tamano en puntos de sus letras.</param>
/// <param name="Negrita">Mayoria de letras en negrita.</param>
/// <param name="Arriba">Borde superior relativo a la pagina (0 = arriba de todo, 1 = abajo).</param>
/// <param name="Abajo">Borde inferior relativo a la pagina.</param>
/// <param name="Bloque">Indice del bloque (parrafo) en orden de lectura.</param>
public sealed record LineaCruda(string Texto, double TamanoFuente, bool Negrita, double Arriba, double Abajo, int Bloque);

public sealed record PaginaCruda(int Numero, IReadOnlyList<LineaCruda> Lineas);

public enum TipoBloque
{
    /// <summary>Titulo o subtitulo de seccion.</summary>
    Titulo,
    /// <summary>Parrafo de contenido.</summary>
    Texto,
    /// <summary>Indice / tabla de contenidos: no se usa para chunks.</summary>
    Indice,
    /// <summary>Bibliografia / referencias: no se usa para chunks.</summary>
    Bibliografia
}

public sealed record Bloque(TipoBloque Tipo, string Texto, int Nivel = 0)
{
    /// <summary>True si el bloque debe entrar en los chunks (Paso 3).</summary>
    public bool EsContenido => Tipo is TipoBloque.Titulo or TipoBloque.Texto;
}

public sealed record PaginaExtraida(int Numero, IReadOnlyList<Bloque> Bloques)
{
    /// <summary>Texto completo de la pagina (se guarda en la tabla paginas).</summary>
    public string Texto => string.Join("\n\n", Bloques.Select(b => b.Texto));
    public int Caracteres => Bloques.Sum(b => b.Texto.Length);
}

public sealed record DocumentoExtraido(
    IReadOnlyList<PaginaExtraida> Paginas,
    string Idioma,
    double TamanoCuerpo,
    IReadOnlyList<string> EncabezadosEliminados,
    IReadOnlyList<string> Advertencias,
    int DatosEnmascarados = 0)
{
    public const string MotivoSinTexto =
        "El PDF no tiene texto extraible (probablemente escaneado). Requiere OCR, que no esta incluido en el piloto.";

    /// <summary>True si la calidad del texto es dudosa: conviene revisarlo antes de confiar en las respuestas.</summary>
    public bool RequiereRevision => Advertencias.Count > 0;
    public int PaginasVacias => Paginas.Count(p => p.Caracteres < LimpiadorPaginas.MinimoCaracteresPagina);

    /// <summary>
    /// PDF escaneado o solo con imagenes: casi todas las paginas vacias o casi nada de texto en total.
    /// No se indexa: el documento queda en estado error con <see cref="MotivoSinTexto"/>.
    /// </summary>
    public bool SinTexto =>
        Paginas.Count == 0
        || PaginasVacias >= Paginas.Count * 0.8
        || Paginas.Sum(p => p.Caracteres) < MinimoCaracteresDocumento;

    public const int MinimoCaracteresDocumento = 300;

    /// <summary>Motivo para dejar el documento en estado error, o null si se puede indexar.</summary>
    public string? MotivoError => SinTexto ? MotivoSinTexto : null;
}

/// <summary>Extrae el texto limpio de un PDF, pagina por pagina.</summary>
public interface IExtractorTexto
{
    DocumentoExtraido Extraer(string rutaPdf, CancellationToken ct = default);
}
