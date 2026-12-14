using Academia.Domain;

namespace Academia.Infrastructure.Busqueda;

/// <summary>Seccion "Busqueda" de appsettings.json (la usan el piloto del Paso 7 y, despues, la API de la Fase 2).</summary>
public sealed class OpcionesBusqueda
{
    public const string Seccion = "Busqueda";

    /// <summary>URL publica del sitio, para los enlaces a los PDF.</summary>
    public string UrlBaseSitio { get; set; } = EnlacesPdf.UrlBasePorDefecto;

    /// <summary>Cuantos chunks trae cada busqueda (vectorial y por palabras) antes de combinarlas.</summary>
    public int Candidatos { get; set; } = 60;

    /// <summary>
    /// Similitud coseno minima para considerar que un proyecto responde a la consulta. Por debajo, no se muestra: el
    /// chat dice que no encontro evidencia en lugar de forzar una respuesta (CU-01, CU-03). Calibrado en el piloto
    /// (Paso 7): las consultas sin respuesta llegaron a 0,50 y los proyectos esperados empezaron en 0,60.
    /// </summary>
    public float UmbralSimilitud { get; set; } = 0.55f;

    /// <summary>
    /// Lo mismo para las recomendaciones de proyectos relacionados (CU-05). Es mas alto porque las fichas comparten
    /// el mismo formato ("Proyecto de investigacion... Carrera... Estado...") y eso sube la similitud entre ellas.
    /// </summary>
    public float UmbralRelacionados { get; set; } = 0.65f;

    /// <summary>Fragmentos que se devuelven por proyecto.</summary>
    public int FragmentosPorProyecto { get; set; } = 3;

    /// <summary>Constante k de la fusion de rankings (Reciprocal Rank Fusion). 60 es el valor habitual.</summary>
    public int ConstanteRrf { get; set; } = 60;
}

/// <summary>Filtros de CU-02. Todos opcionales; el texto se compara sin tildes ni mayusculas y por coincidencia parcial.</summary>
public sealed record FiltrosBusqueda(
    string? Carrera = null,
    int? AnioDesde = null,
    int? AnioHasta = null,
    string? Autor = null,
    string? TipoProyecto = null,
    bool SoloConInforme = false)
{
    public static readonly FiltrosBusqueda Ninguno = new();

    [System.Text.Json.Serialization.JsonIgnore]
    public bool Vacios => Carrera is null && AnioDesde is null && AnioHasta is null && Autor is null && TipoProyecto is null && !SoloConInforme;
}

/// <summary>Resultado de una busqueda: proyectos ordenados por relevancia, cada uno con sus mejores fragmentos.</summary>
/// <param name="SinEvidencia">True si ningun proyecto supera el umbral: hay que decir que no se encontro y sugerir reformular.</param>
/// <param name="MejorSimilitud">La similitud mas alta encontrada, aunque no supere el umbral (para calibrar).</param>
/// <param name="Descartados">Proyectos que aparecieron pero no superaron el umbral.</param>
public sealed record ResultadoBusqueda(
    IReadOnlyList<ProyectoEncontrado> Proyectos,
    bool SinEvidencia,
    float MejorSimilitud,
    IReadOnlyList<ProyectoEncontrado> Descartados,
    TimeSpan Duracion);

public sealed record ProyectoEncontrado(
    int IdInv,
    string Titulo,
    IReadOnlyList<string> Carreras,
    int? Anio,
    bool TieneInforme,
    double Puntaje,
    float Similitud,
    IReadOnlyList<FragmentoEncontrado> Fragmentos);

/// <param name="ChunkId">Para pedir su contexto (paginas completas) a la API.</param>
/// <param name="DocumentoId">Informe del fragmento (null en las fichas), para pedir sus paginas.</param>
/// <param name="Enlace">PDF del sitio en la pagina del fragmento (null en las fichas).</param>
public sealed record FragmentoEncontrado(
    long ChunkId,
    Guid? DocumentoId,
    TipoChunk Tipo,
    string? Seccion,
    int? PaginaInicio,
    int? PaginaFin,
    string Texto,
    float Similitud,
    string? Enlace);
