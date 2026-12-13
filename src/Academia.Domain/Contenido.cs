using NpgsqlTypes;
using Pgvector;

namespace Academia.Domain;

/// <summary>
/// Texto limpio de una pagina del PDF (Paso 2). Se usa para la "ventana expandida"
/// (small-to-big) en la Fase 2: se busca por chunk y se devuelve la pagina completa.
/// </summary>
public class Pagina
{
    public Guid DocumentoId { get; set; }
    public int NumeroPagina { get; set; }
    public string Texto { get; set; } = "";
}

/// <summary>
/// Unidad de busqueda del indice (Pasos 3 y 4): un fragmento de un informe final o la ficha de un proyecto.
/// Las dos viven en la misma tabla para que la Fase 2 las busque con una sola consulta.
/// </summary>
public class Chunk
{
    public const int DimensionEmbedding = 1024;

    public long ChunkId { get; set; }
    public TipoChunk Tipo { get; set; } = TipoChunk.Fragmento;

    /// <summary>Proyecto al que pertenece (fragmentos y fichas). Permite filtrar sin pasar por documentos.</summary>
    public int IdInv { get; set; }

    /// <summary>Documento del fragmento. Null en las fichas.</summary>
    public Guid? DocumentoId { get; set; }

    /// <summary>Orden dentro del documento (0, 1, 2...). En las fichas, 0.</summary>
    public int Indice { get; set; }

    /// <summary>Paginas del PDF que abarca el fragmento (para el enlace #page=N). Null en las fichas.</summary>
    public int? PaginaInicio { get; set; }
    public int? PaginaFin { get; set; }

    /// <summary>Seccion del informe ("4 Marco teórico > 4.6 El turismo rural").</summary>
    public string? Seccion { get; set; }

    /// <summary>
    /// Encabezado de contexto (proyecto, año, carrera, seccion). Se antepone al texto para el embedding y la
    /// busqueda lexica, pero no se muestra como parte de la cita.
    /// </summary>
    public string Contexto { get; set; } = "";

    /// <summary>Texto del fragmento, tal como se cita.</summary>
    public string Texto { get; set; } = "";
    public int Tokens { get; set; }
    public Vector? Embedding { get; set; }

    /// <summary>Columna generada por PostgreSQL (busqueda lexica de la Fase 2). Solo lectura.</summary>
    public NpgsqlTsVector? Tsv { get; set; }
}
