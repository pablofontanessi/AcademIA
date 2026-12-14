using Academia.Domain;

namespace Academia.Infrastructure.Busqueda;

/// <summary>Busqueda del chat (CU-01, CU-02, CU-03 y CU-05). Implementada por <see cref="BuscadorHibrido"/>.</summary>
public interface IBuscador
{
    Task<ResultadoBusqueda> BuscarAsync(string consulta, FiltrosBusqueda? filtros, int maxProyectos, CancellationToken ct);

    /// <exception cref="ProyectoNoEncontradoException">El proyecto no existe o no tiene ficha.</exception>
    Task<ResultadoBusqueda> RelacionadosAsync(int idInv, int maxProyectos, CancellationToken ct);
}

/// <summary>
/// Lecturas del indice que no son busquedas: el detalle de un proyecto, el contexto de un fragmento (la "ventana
/// ampliada": las paginas completas donde esta), las paginas de un informe (para resumirlo, CU-04) y los valores
/// disponibles para filtrar (CU-02). Solo se ven los documentos indexados y los proyectos vigentes.
/// </summary>
public interface IConsultasIndice
{
    Task<DetalleProyecto?> ProyectoAsync(int idInv, CancellationToken ct);

    /// <param name="paginasAlrededor">Paginas extra antes y despues del fragmento (0 = solo las suyas).</param>
    Task<ContextoFragmento?> ContextoAsync(long chunkId, int paginasAlrededor, CancellationToken ct);

    Task<PaginasDocumento?> PaginasAsync(Guid documentoId, int desde, int hasta, CancellationToken ct);

    Task<ValoresFiltros> FiltrosAsync(CancellationToken ct);

    Task<EstadoServicio> EstadoAsync(CancellationToken ct);
}

public sealed class ProyectoNoEncontradoException(int idInv)
    : Exception($"El proyecto {idInv} no existe o no tiene ficha en el indice.")
{
    public int IdInv { get; } = idInv;
}

/// <summary>Ficha completa de un proyecto con sus informes finales indexados (CU-04, CU-06).</summary>
/// <param name="Estado">"Finalizado, con informe final", "En curso (...)" o "Sin informe final cargado (...)".</param>
public sealed record DetalleProyecto(
    int IdInv,
    string Titulo,
    string? TipoProyecto,
    IReadOnlyList<string> Carreras,
    string? Director,
    IReadOnlyList<string> Integrantes,
    IReadOnlyList<string> PalabrasClave,
    DateOnly? FechaInicio,
    DateOnly? FechaFin,
    int? Convocatoria,
    string? Resumen,
    string Estado,
    IReadOnlyList<InformeProyecto> Informes);

/// <param name="Secciones">Secciones detectadas, en orden, con la pagina donde empiezan (para navegar y resumir).</param>
public sealed record InformeProyecto(
    Guid DocumentoId,
    int IdAct,
    string NombreArchivo,
    DateOnly? Fecha,
    int? TotalPaginas,
    int? TotalFragmentos,
    string Enlace,
    IReadOnlyList<SeccionInforme> Secciones);

public sealed record SeccionInforme(string Titulo, int Pagina, string Enlace);

/// <summary>Un fragmento con las paginas completas donde esta (ventana ampliada para el chat).</summary>
public sealed record ContextoFragmento(
    long ChunkId,
    TipoChunk Tipo,
    int IdInv,
    string TituloProyecto,
    Guid? DocumentoId,
    string? Seccion,
    int? PaginaInicio,
    int? PaginaFin,
    string Texto,
    IReadOnlyList<PaginaTexto> Paginas,
    string? Enlace);

public sealed record PaginasDocumento(
    Guid DocumentoId,
    int IdInv,
    string TituloProyecto,
    int TotalPaginas,
    IReadOnlyList<PaginaTexto> Paginas,
    string Enlace);

public sealed record PaginaTexto(int Numero, string Texto, string Enlace);

/// <summary>Valores que existen realmente en el indice para cada filtro (CU-02: "validar que metadatos existen").</summary>
public sealed record ValoresFiltros(
    IReadOnlyList<string> Carreras,
    IReadOnlyList<string> TiposProyecto,
    int? AnioMinimo,
    int? AnioMaximo,
    int Proyectos,
    int ProyectosConInforme);

public sealed record EstadoServicio(
    int InformesIndexados,
    int Fragmentos,
    int Fichas,
    int Proyectos,
    string Modelo,
    DateTime? UltimaIndexacion);
