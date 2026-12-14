using Academia.Domain;
using Academia.Infrastructure.Persistencia;
using Academia.Ingestion.Fragmentacion;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Academia.Infrastructure.Busqueda;

/// <inheritdoc cref="IConsultasIndice"/>
public sealed class ConsultasIndice(
    AcademiaDbContext db,
    IOptions<OpcionesBusqueda> busqueda,
    IOptions<OpcionesModelo> modelo,
    TimeProvider reloj) : IConsultasIndice
{
    /// <summary>Maximo de secciones por informe en el detalle de un proyecto.</summary>
    public const int MaximoSecciones = 80;

    /// <summary>Maximo de paginas por pedido (un informe largo tiene mas de 100).</summary>
    public const int MaximoPaginas = 30;

    private readonly string _url = busqueda.Value.UrlBaseSitio;

    public async Task<DetalleProyecto?> ProyectoAsync(int idInv, CancellationToken ct)
    {
        var p = await db.Proyectos.AsNoTracking().FirstOrDefaultAsync(x => x.IdInv == idInv && x.Vigente, ct);
        if (p is null) return null;

        var documentos = await db.Documentos.AsNoTracking()
            .Where(d => d.IdInv == idInv && d.Estado == EstadoDocumento.Indexado)
            .OrderBy(d => d.FechaActividad).ThenBy(d => d.IdAct)
            .ToListAsync(ct);
        var ids = documentos.Select(d => d.DocumentoId).ToList();
        var secciones = await db.Chunks.AsNoTracking()
            .Where(c => c.DocumentoId != null && ids.Contains(c.DocumentoId.Value) && c.Seccion != null)
            .Select(c => new { DocumentoId = c.DocumentoId!.Value, Seccion = c.Seccion!, c.Indice, Pagina = c.PaginaInicio ?? 1 })
            .ToListAsync(ct);
        // "Con informe" igual que la ficha: cuenta aunque no se haya podido indexar (escaneado, duplicado).
        var tieneInforme = await db.Documentos.AnyAsync(d => d.IdInv == idInv && d.Estado != EstadoDocumento.Baja, ct);

        var informes = documentos.Select(d => new InformeProyecto(
                d.DocumentoId, d.IdAct, d.NombreArchivo, d.FechaActividad, d.TotalPaginas, d.TotalChunks,
                EnlacesPdf.Construir(_url, d),
                secciones.Where(s => s.DocumentoId == d.DocumentoId)
                    .GroupBy(s => s.Seccion)
                    .Select(g => (Primero: g.Min(s => s.Indice), Titulo: g.Key, Pagina: g.Min(s => s.Pagina)))
                    .OrderBy(s => s.Primero)
                    .Take(MaximoSecciones)
                    .Select(s => new SeccionInforme(s.Titulo, s.Pagina, EnlacesPdf.Construir(_url, d, s.Pagina)))
                    .ToList()))
            .ToList();

        return new DetalleProyecto(p.IdInv, p.Titulo, p.TipoProyecto, p.Carreras, p.Director, p.Integrantes, p.PalabrasClave,
            p.FechaInicio, p.FechaFin, p.Convocatoria, p.Resumen, FichaProyecto.Estado(p, tieneInforme, Hoy()), informes);
    }

    public async Task<ContextoFragmento?> ContextoAsync(long chunkId, int paginasAlrededor, CancellationToken ct)
    {
        var c = await db.Chunks.AsNoTracking()
            .Where(x => x.ChunkId == chunkId)
            .Select(x => new { x.ChunkId, x.Tipo, x.IdInv, x.DocumentoId, x.Seccion, x.PaginaInicio, x.PaginaFin, x.Texto })
            .FirstOrDefaultAsync(ct);
        if (c is null) return null;

        var proyecto = await db.Proyectos.AsNoTracking().Where(p => p.IdInv == c.IdInv && p.Vigente)
            .Select(p => p.Titulo).FirstOrDefaultAsync(ct);
        if (proyecto is null) return null;
        if (c.DocumentoId is not { } documentoId)
            return new ContextoFragmento(c.ChunkId, c.Tipo, c.IdInv, proyecto, null, c.Seccion, null, null, c.Texto, [], null);

        var doc = await DocumentoVisibleAsync(documentoId, ct);
        if (doc is null) return null;
        var alrededor = Math.Clamp(paginasAlrededor, 0, 2);
        var desde = Math.Max(1, (c.PaginaInicio ?? 1) - alrededor);
        var hasta = Math.Min(doc.TotalPaginas ?? int.MaxValue, (c.PaginaFin ?? c.PaginaInicio ?? 1) + alrededor);
        var paginas = await LeerPaginasAsync(doc, desde, hasta, ct);
        return new ContextoFragmento(c.ChunkId, c.Tipo, c.IdInv, proyecto, documentoId, c.Seccion, c.PaginaInicio, c.PaginaFin,
            c.Texto, paginas, EnlacesPdf.Construir(_url, doc, c.PaginaInicio));
    }

    public async Task<PaginasDocumento?> PaginasAsync(Guid documentoId, int desde, int hasta, CancellationToken ct)
    {
        var doc = await DocumentoVisibleAsync(documentoId, ct);
        if (doc is null) return null;
        var total = doc.TotalPaginas ?? 0;
        desde = Math.Max(1, desde);
        hasta = Math.Min(Math.Min(hasta, total), desde + MaximoPaginas - 1);
        var titulo = await db.Proyectos.AsNoTracking().Where(p => p.IdInv == doc.IdInv).Select(p => p.Titulo).FirstAsync(ct);
        return new PaginasDocumento(doc.DocumentoId, doc.IdInv, titulo, total,
            hasta < desde ? [] : await LeerPaginasAsync(doc, desde, hasta, ct), EnlacesPdf.Construir(_url, doc));
    }

    public async Task<ValoresFiltros> FiltrosAsync(CancellationToken ct)
    {
        var proyectos = await db.Proyectos.AsNoTracking().Where(p => p.Vigente)
            .Select(p => new { p.IdInv, p.Carreras, p.TipoProyecto, p.Convocatoria, p.FechaInicio })
            .ToListAsync(ct);
        var conInforme = await db.Documentos.AsNoTracking().Where(d => d.Estado == EstadoDocumento.Indexado)
            .Select(d => d.IdInv).Distinct().CountAsync(ct);
        var anios = proyectos.Select(p => p.Convocatoria ?? p.FechaInicio?.Year).Where(a => a is not null).ToList();
        return new ValoresFiltros(
            proyectos.SelectMany(p => p.Carreras).Where(c => !string.IsNullOrWhiteSpace(c)).Distinct().Order().ToList(),
            proyectos.Select(p => p.TipoProyecto).Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t!).Distinct().Order().ToList(),
            anios.Min(), anios.Max(), proyectos.Count, conInforme);
    }

    public async Task<EstadoServicio> EstadoAsync(CancellationToken ct)
    {
        var indexados = db.Documentos.AsNoTracking().Where(d => d.Estado == EstadoDocumento.Indexado);
        return new EstadoServicio(
            await indexados.CountAsync(ct),
            await db.Chunks.CountAsync(c => c.Tipo == TipoChunk.Fragmento, ct),
            await db.Chunks.CountAsync(c => c.Tipo == TipoChunk.Ficha, ct),
            await db.Proyectos.CountAsync(p => p.Vigente, ct),
            modelo.Value.Nombre,
            await indexados.MaxAsync(d => d.FechaIndexacion, ct));
    }

    // ---------------------------------------------------------------- auxiliares

    /// <summary>Solo documentos indexados de proyectos vigentes: lo demas no es consultable.</summary>
    private Task<Documento?> DocumentoVisibleAsync(Guid documentoId, CancellationToken ct) =>
        db.Documentos.AsNoTracking()
            .Where(d => d.DocumentoId == documentoId && d.Estado == EstadoDocumento.Indexado && d.Proyecto!.Vigente)
            .FirstOrDefaultAsync(ct);

    private async Task<IReadOnlyList<PaginaTexto>> LeerPaginasAsync(Documento doc, int desde, int hasta, CancellationToken ct) =>
        (await db.Paginas.AsNoTracking()
            .Where(p => p.DocumentoId == doc.DocumentoId && p.NumeroPagina >= desde && p.NumeroPagina <= hasta)
            .OrderBy(p => p.NumeroPagina)
            .ToListAsync(ct))
        .Select(p => new PaginaTexto(p.NumeroPagina, p.Texto, EnlacesPdf.Construir(_url, doc, p.NumeroPagina)))
        .ToList();

    private DateOnly Hoy() => DateOnly.FromDateTime(reloj.GetLocalNow().Date);
}
