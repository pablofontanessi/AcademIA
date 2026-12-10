using Academia.Domain;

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
}

/// <summary>Garantiza una sola corrida a la vez.</summary>
public interface IRunLock
{
    /// <summary>Devuelve el bloqueo tomado (liberar con Dispose) o null si otra corrida lo tiene.</summary>
    IDisposable? IntentarAdquirir();
}
