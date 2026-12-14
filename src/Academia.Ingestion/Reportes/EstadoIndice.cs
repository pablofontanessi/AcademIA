using Academia.Domain;

namespace Academia.Ingestion.Reportes;

/// <summary>Foto del indice para los reportes (Paso 6).</summary>
/// <param name="Documentos">Cantidad de documentos por estado.</param>
/// <param name="ChunksSinVector">Chunks sin embedding: deberia ser 0; si no, algo quedo a medias.</param>
/// <param name="ProyectosConInforme">Proyectos con al menos un informe final (en cualquier estado salvo baja).</param>
/// <param name="RequierenAtencion">Documentos en error o todavia pendientes, con el motivo.</param>
/// <param name="UltimasCorridas">Las ultimas corridas registradas, de la mas nueva a la mas vieja (sin detalle).</param>
public sealed record EstadoIndice(
    IReadOnlyDictionary<EstadoDocumento, int> Documentos,
    int Paginas,
    int Fragmentos,
    int Fichas,
    int ChunksSinVector,
    int ProyectosVigentes,
    int ProyectosConInforme,
    IReadOnlyList<DocumentoParaRevisar> RequierenAtencion,
    IReadOnlyList<Corrida> UltimasCorridas)
{
    public int Cantidad(EstadoDocumento estado) => Documentos.GetValueOrDefault(estado);
}

/// <summary>Documento que necesita que alguien lo mire: en error o sin indexar.</summary>
public sealed record DocumentoParaRevisar(
    int IdAct,
    int IdInv,
    string? TituloProyecto,
    string NombreArchivo,
    EstadoDocumento Estado,
    string? Motivo,
    DateTime FechaActualizacion);
