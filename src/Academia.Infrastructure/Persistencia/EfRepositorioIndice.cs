using Academia.Domain;
using Academia.Ingestion;
using Academia.Ingestion.Reportes;
using Microsoft.EntityFrameworkCore;

namespace Academia.Infrastructure.Persistencia;

public sealed class EfRepositorioIndice(AcademiaDbContext db) : IRepositorioIndice
{
    public async Task SincronizarProyectosAsync(IReadOnlyList<Proyecto> proyectos, DateTime ahoraUtc, CancellationToken ct)
    {
        var existentes = await db.Proyectos.ToDictionaryAsync(p => p.IdInv, ct);
        var conDocumentos = (await db.Documentos.Select(d => d.IdInv).Distinct().ToListAsync(ct)).ToHashSet();

        foreach (var origen in proyectos)
        {
            if (existentes.Remove(origen.IdInv, out var actual))
            {
                if (actual.ActualizarDesde(origen)) actual.FechaSincronizacion = ahoraUtc;
            }
            else
            {
                origen.Vigente = true;
                origen.FechaSincronizacion = ahoraUtc;
                db.Proyectos.Add(origen);
            }
        }

        // Los que quedaron ya no estan en MySQL.
        foreach (var huerfano in existentes.Values)
        {
            if (conDocumentos.Contains(huerfano.IdInv))
            {
                if (huerfano.Vigente)
                {
                    huerfano.Vigente = false;
                    huerfano.FechaSincronizacion = ahoraUtc;
                }
            }
            else
            {
                db.Proyectos.Remove(huerfano);
            }
        }

        await db.SaveChangesAsync(ct);
    }

    public Task<Dictionary<int, Documento>> CargarDocumentosAsync(CancellationToken ct) =>
        db.Documentos.ToDictionaryAsync(d => d.IdAct, ct);

    public async Task GuardarDocumentoAsync(Documento documento, bool borrarContenidoIndexado, CancellationToken ct)
    {
        if (db.Entry(documento).State == EntityState.Detached) db.Documentos.Add(documento);
        var entrada = db.Entry(documento);

        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            if (borrarContenidoIndexado && entrada.State != EntityState.Added)
            {
                await db.Chunks.Where(c => c.DocumentoId == documento.DocumentoId).ExecuteDeleteAsync(ct);
                await db.Paginas.Where(p => p.DocumentoId == documento.DocumentoId).ExecuteDeleteAsync(ct);
            }
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch
        {
            // Dejar el contexto limpio para los documentos siguientes de la corrida.
            if (entrada.State == EntityState.Added)
            {
                entrada.State = EntityState.Detached;
            }
            else
            {
                try { await entrada.ReloadAsync(CancellationToken.None); }
                catch { entrada.State = EntityState.Detached; } // base caida: se recarga en la proxima corrida
            }
            throw;
        }
    }

    public async Task GuardarCorridaAsync(Corrida corrida, CancellationToken ct)
    {
        db.Corridas.Add(corrida);
        await db.SaveChangesAsync(ct);
    }

    public async Task GuardarIndexacionAsync(Documento documento, IReadOnlyList<Pagina> paginas, IReadOnlyList<Chunk> chunks, CancellationToken ct)
    {
        if (db.Entry(documento).State == EntityState.Detached) db.Documentos.Attach(documento).State = EntityState.Modified;
        var entrada = db.Entry(documento);
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await db.Chunks.Where(c => c.DocumentoId == documento.DocumentoId).ExecuteDeleteAsync(ct);
            await db.Paginas.Where(p => p.DocumentoId == documento.DocumentoId).ExecuteDeleteAsync(ct);
            db.Paginas.AddRange(paginas);
            db.Chunks.AddRange(chunks);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch
        {
            try { await entrada.ReloadAsync(CancellationToken.None); }
            catch { entrada.State = EntityState.Detached; }
            throw;
        }
        finally
        {
            // Los textos y vectores no se vuelven a usar en la corrida: no acumularlos en memoria.
            Soltar(paginas);
            Soltar(chunks);
            documento.Paginas.Clear();
            documento.Chunks.Clear();
        }
    }

    public async Task<IReadOnlyList<FichaGuardada>> CargarFichasAsync(CancellationToken ct) =>
        await db.Chunks.AsNoTracking()
            .Where(c => c.Tipo == TipoChunk.Ficha)
            .Select(c => new FichaGuardada(c.IdInv, c.Contexto, c.Texto, c.Embedding != null))
            .ToListAsync(ct);

    public async Task GuardarFichasAsync(IReadOnlyList<Chunk> fichas, IReadOnlyCollection<int> borrarIdInv, CancellationToken ct)
    {
        var reemplazar = fichas.Select(f => f.IdInv).Concat(borrarIdInv).Distinct().ToList();
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await db.Chunks.Where(c => c.Tipo == TipoChunk.Ficha && reemplazar.Contains(c.IdInv)).ExecuteDeleteAsync(ct);
            db.Chunks.AddRange(fichas);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        finally
        {
            Soltar(fichas);
        }
    }

    public async Task<EstadoIndice> ObtenerEstadoAsync(int ultimasCorridas, CancellationToken ct)
    {
        var porEstado = await db.Documentos.AsNoTracking()
            .GroupBy(d => d.Estado)
            .Select(g => new { Estado = g.Key, Cantidad = g.Count() })
            .ToDictionaryAsync(x => x.Estado, x => x.Cantidad, ct);
        var porTipo = await db.Chunks.AsNoTracking()
            .GroupBy(c => c.Tipo)
            .Select(g => new { Tipo = g.Key, Cantidad = g.Count() })
            .ToDictionaryAsync(x => x.Tipo, x => x.Cantidad, ct);

        var revisar = await db.Documentos.AsNoTracking()
            .Where(d => d.Estado == EstadoDocumento.Error || d.Estado == EstadoDocumento.Pendiente)
            .OrderBy(d => d.IdAct)
            .Select(d => new DocumentoParaRevisar(d.IdAct, d.IdInv, d.Proyecto!.Titulo, d.NombreArchivo, d.Estado, d.Motivo, d.FechaActualizacion))
            .ToListAsync(ct);

        var corridas = ultimasCorridas <= 0
            ? []
            : await db.Corridas.AsNoTracking().OrderByDescending(c => c.CorridaId).Take(ultimasCorridas).ToListAsync(ct);

        return new EstadoIndice(
            porEstado,
            Paginas: await db.Paginas.CountAsync(ct),
            Fragmentos: porTipo.GetValueOrDefault(TipoChunk.Fragmento),
            Fichas: porTipo.GetValueOrDefault(TipoChunk.Ficha),
            ChunksSinVector: await db.Chunks.CountAsync(c => c.Embedding == null, ct),
            ProyectosVigentes: await db.Proyectos.CountAsync(p => p.Vigente, ct),
            ProyectosConInforme: await db.Documentos.Where(d => d.Estado != EstadoDocumento.Baja).Select(d => d.IdInv).Distinct().CountAsync(ct),
            revisar,
            corridas);
    }

    private void Soltar<T>(IEnumerable<T> entidades) where T : class
    {
        foreach (var e in entidades) db.Entry(e).State = EntityState.Detached;
    }
}
