using Academia.Domain;
using Academia.Ingestion.Reportes;

namespace Academia.Ingestion;

/// <summary>Actividad de MySQL con archivo, candidata a indexarse.</summary>
public sealed record ActividadOrigen(int IdAct, int IdInv, string TipoActividad, DateOnly? Fecha, string RutaPdf);

/// <summary>Lo leido del sistema de investigaciones en una corrida.</summary>
public sealed record DatosOrigen(IReadOnlyList<Proyecto> Proyectos, IReadOnlyList<ActividadOrigen> Actividades);

/// <summary>Fuente de verdad de los metadatos: la base MySQL del sitio (solo lectura).</summary>
public interface IFuenteInvestigaciones
{
    /// <summary>
    /// Devuelve todos los proyectos y las actividades de los tipos indicados que tienen archivo
    /// y pertenecen a un proyecto existente.
    /// </summary>
    Task<DatosOrigen> LeerAsync(IReadOnlyCollection<string> tiposActividad, CancellationToken ct);
}

/// <summary>Persistencia del indice (PostgreSQL).</summary>
public interface IRepositorioIndice
{
    /// <summary>Inserta o actualiza los proyectos; los que ya no estan en el origen quedan como no vigentes (o se borran si no tienen documentos).</summary>
    Task SincronizarProyectosAsync(IReadOnlyList<Proyecto> proyectos, DateTime ahoraUtc, CancellationToken ct);

    /// <summary>Todos los documentos registrados, por IdAct. Las instancias quedan vinculadas al repositorio para <see cref="GuardarDocumentoAsync"/>.</summary>
    Task<Dictionary<int, Documento>> CargarDocumentosAsync(CancellationToken ct);

    /// <summary>
    /// Guarda un documento (nuevo o existente) en una transaccion. Si <paramref name="borrarContenidoIndexado"/>
    /// es true, en la misma transaccion borra sus paginas y chunks (contenido de una version anterior).
    /// </summary>
    Task GuardarDocumentoAsync(Documento documento, bool borrarContenidoIndexado, CancellationToken ct);

    Task GuardarCorridaAsync(Corrida corrida, CancellationToken ct);

    /// <summary>
    /// Paso 5. En una sola transaccion: borra las paginas y chunks anteriores del documento, inserta los nuevos y
    /// guarda el documento (ya en estado Indexado). Si algo falla no queda nada a medias.
    /// </summary>
    Task GuardarIndexacionAsync(Documento documento, IReadOnlyList<Pagina> paginas, IReadOnlyList<Chunk> chunks, CancellationToken ct);

    /// <summary>Las fichas guardadas, sin el vector, para decidir cuales cambiaron.</summary>
    Task<IReadOnlyList<FichaGuardada>> CargarFichasAsync(CancellationToken ct);

    /// <summary>En una transaccion: reemplaza las fichas de los proyectos de <paramref name="fichas"/> y borra las de <paramref name="borrarIdInv"/>.</summary>
    Task GuardarFichasAsync(IReadOnlyList<Chunk> fichas, IReadOnlyCollection<int> borrarIdInv, CancellationToken ct);

    /// <summary>Paso 6: foto del indice para los reportes, con las ultimas <paramref name="ultimasCorridas"/> corridas.</summary>
    Task<EstadoIndice> ObtenerEstadoAsync(int ultimasCorridas, CancellationToken ct);
}

/// <summary>Ficha de proyecto tal como esta en el indice.</summary>
public sealed record FichaGuardada(int IdInv, string Contexto, string Texto, bool TieneEmbedding);

/// <summary>
/// Paso 5: deja consultables los documentos pendientes (texto, fragmentos y vectores) y mantiene al dia las fichas
/// de los proyectos. Corre al final de cada corrida, despues de la sincronizacion del Paso 1.
/// </summary>
public interface IIndexador
{
    /// <param name="documentos">Documentos del indice (los mismos que actualizo la sincronizacion).</param>
    /// <param name="proyectos">Proyectos vigentes leidos de MySQL.</param>
    /// <param name="reindexar">True para rehacer tambien los ya indexados y los errores de contenido (cambio de reglas o de modelo).</param>
    Task IndexarAsync(Corrida corrida, IReadOnlyDictionary<int, Documento> documentos, IReadOnlyList<Proyecto> proyectos,
        bool reindexar, CancellationToken ct);
}

/// <summary>Garantiza una sola corrida a la vez.</summary>
public interface IRunLock
{
    /// <summary>Devuelve el bloqueo tomado (liberar con Dispose) o null si otra corrida lo tiene.</summary>
    IDisposable? IntentarAdquirir();
}
