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

/// <summary>Fragmento vectorizado (Pasos 3 y 4).</summary>
public class Chunk
{
    public const int DimensionEmbedding = 1024;

    public long ChunkId { get; set; }
    public Guid DocumentoId { get; set; }
    public int Indice { get; set; }
    public int PaginaInicio { get; set; }
    public int PaginaFin { get; set; }
    public string? Seccion { get; set; }
    public string Texto { get; set; } = "";
    public int Tokens { get; set; }
    public Vector? Embedding { get; set; }

    /// <summary>Columna generada por PostgreSQL (busqueda lexica de la Fase 2). Solo lectura.</summary>
    public NpgsqlTsVector? Tsv { get; set; }
}
