using System.Security.Cryptography;
using System.Text;
using Academia.Domain;
using Academia.Ingestion;
using Academia.Ingestion.Reportes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Academia.Tests.Soporte;

/// <summary>Sitio PHP simulado (carpeta investigacion/pdf) + carpeta de datos + fuente y repositorio en memoria.</summary>
public sealed class Escenario : IDisposable
{
    private readonly string _base = Path.Combine(Path.GetTempPath(), "academia-tests", Guid.NewGuid().ToString("N"));

    public Escenario()
    {
        Directory.CreateDirectory(CarpetaPdf);
        Directory.CreateDirectory(Datos);
        Fuente.Proyectos.Add(new Proyecto { IdInv = 10, Titulo = "Proyecto diez" });
        Fuente.Proyectos.Add(new Proyecto { IdInv = 20, Titulo = "Proyecto veinte" });
    }

    public string RaizSitio => Path.Combine(_base, "investigacion");
    public string CarpetaPdf => Path.Combine(RaizSitio, "pdf");
    public string Datos => Path.Combine(_base, "datos");

    public FuenteFalsa Fuente { get; } = new();
    public RepositorioFalso Repo { get; } = new();
    public RelojFijo Reloj { get; } = new(new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero));
    public IRunLock? Bloqueo { get; set; }

    public OpcionesIngesta Opciones => new()
    {
        RaizSitio = RaizSitio,
        CarpetaDatos = Datos,
        SegundosEstabilidadArchivo = 10
    };

    /// <summary>Paso 5 de las pruebas: null = solo la sincronizacion del Paso 1.</summary>
    public IIndexador? Indexador { get; set; }

    public IngestionRunner Runner() => new(Fuente, Repo, Bloqueo ?? new FileRunLock(Opciones.RutaBloqueo),
        Options.Create(Opciones), Reloj, NullLogger<IngestionRunner>.Instance, Indexador);

    public Task<ResultadoEjecucion> CorrerAsync(ModoCorrida modo = ModoCorrida.Manual, bool reindexar = false) =>
        Runner().EjecutarAsync(modo, CancellationToken.None, reindexar);

    /// <summary>Escribe un PDF en el sitio con fecha "hace una hora" (estable) y devuelve la ruta tal como la guarda MySQL.</summary>
    public string EscribirPdf(string nombre, string contenido, TimeSpan? antiguedad = null)
    {
        var ruta = Path.Combine(CarpetaPdf, nombre);
        File.WriteAllText(ruta, contenido);
        File.SetLastWriteTimeUtc(ruta, Reloj.GetUtcNow().UtcDateTime - (antiguedad ?? TimeSpan.FromHours(1)));
        return "/pdf/" + nombre;
    }

    public void Actividad(int idAct, string rutaPdf, int idInv = 10, string tipo = "FINALIZACION") =>
        Fuente.Actividades.Add(new ActividadOrigen(idAct, idInv, tipo, new DateOnly(2025, 12, 1), rutaPdf));

    public static string Sha256(string contenido) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(contenido)));

    public void Dispose()
    {
        try { Directory.Delete(_base, recursive: true); } catch (IOException) { }
    }
}

public sealed class RelojFijo(DateTimeOffset inicio) : TimeProvider
{
    public DateTimeOffset Ahora { get; set; } = inicio;
    public override DateTimeOffset GetUtcNow() => Ahora;
    public void Avanzar(TimeSpan t) => Ahora += t;
}

public sealed class FuenteFalsa : IFuenteInvestigaciones
{
    public List<Proyecto> Proyectos { get; } = [];
    public List<ActividadOrigen> Actividades { get; } = [];
    public List<IReadOnlyCollection<string>> TiposPedidos { get; } = [];

    public Task<DatosOrigen> LeerAsync(IReadOnlyCollection<string> tiposActividad, CancellationToken ct)
    {
        TiposPedidos.Add(tiposActividad);
        // Copias nuevas en cada lectura, como haria la base.
        var proyectos = Proyectos.Select(p => new Proyecto { IdInv = p.IdInv, Titulo = p.Titulo }).ToList();
        return Task.FromResult(new DatosOrigen(proyectos, Actividades.ToList()));
    }
}

public sealed class RepositorioFalso : IRepositorioIndice
{
    public Dictionary<int, Proyecto> Proyectos { get; } = [];
    public Dictionary<int, Documento> Documentos { get; } = [];
    public List<Corrida> Corridas { get; } = [];
    public List<Guid> ContenidoBorrado { get; } = [];
    public int Guardados { get; private set; }

    public Task SincronizarProyectosAsync(IReadOnlyList<Proyecto> proyectos, DateTime ahoraUtc, CancellationToken ct)
    {
        foreach (var p in proyectos)
        {
            if (Proyectos.TryGetValue(p.IdInv, out var actual)) actual.ActualizarDesde(p);
            else Proyectos[p.IdInv] = p;
        }
        return Task.CompletedTask;
    }

    public Task<Dictionary<int, Documento>> CargarDocumentosAsync(CancellationToken ct) =>
        Task.FromResult(Documentos.Values.ToDictionary(d => d.IdAct));

    public Task GuardarDocumentoAsync(Documento documento, bool borrarContenidoIndexado, CancellationToken ct)
    {
        if (!Proyectos.ContainsKey(documento.IdInv))
            throw new InvalidOperationException($"FK: no existe el proyecto {documento.IdInv}");
        Documentos[documento.IdAct] = documento;
        if (borrarContenidoIndexado) ContenidoBorrado.Add(documento.DocumentoId);
        Guardados++;
        return Task.CompletedTask;
    }

    public Task GuardarCorridaAsync(Corrida corrida, CancellationToken ct)
    {
        Corridas.Add(corrida);
        return Task.CompletedTask;
    }

    // Paso 5
    public Dictionary<Guid, List<Pagina>> Paginas { get; } = [];
    public Dictionary<Guid, List<Chunk>> Chunks { get; } = [];
    public Dictionary<int, Chunk> Fichas { get; } = [];
    public int GuardadosFichas { get; private set; }
    /// <summary>Si se asigna, GuardarIndexacionAsync falla con esta excepcion (base caida).</summary>
    public Exception? FallaIndexacion { get; set; }

    public Task GuardarIndexacionAsync(Documento documento, IReadOnlyList<Pagina> paginas, IReadOnlyList<Chunk> chunks, CancellationToken ct)
    {
        if (FallaIndexacion is not null) throw FallaIndexacion;
        Documentos[documento.IdAct] = documento;
        Paginas[documento.DocumentoId] = paginas.ToList();
        Chunks[documento.DocumentoId] = chunks.ToList();
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<FichaGuardada>> CargarFichasAsync(CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<FichaGuardada>>(
            Fichas.Values.Select(f => new FichaGuardada(f.IdInv, f.Contexto, f.Texto, f.Embedding is not null)).ToList());

    /// <summary>Si se asigna, ObtenerEstadoAsync falla con esta excepcion.</summary>
    public Exception? FallaEstado { get; set; }

    public Task<EstadoIndice> ObtenerEstadoAsync(int ultimasCorridas, CancellationToken ct)
    {
        if (FallaEstado is not null) throw FallaEstado;
        var docs = Documentos.Values.ToList();
        var chunks = Chunks.Values.SelectMany(c => c).Concat(Fichas.Values).ToList();
        return Task.FromResult(new EstadoIndice(
            docs.GroupBy(d => d.Estado).ToDictionary(g => g.Key, g => g.Count()),
            Paginas.Values.Sum(p => p.Count),
            chunks.Count(c => c.Tipo == TipoChunk.Fragmento),
            chunks.Count(c => c.Tipo == TipoChunk.Ficha),
            chunks.Count(c => c.Embedding is null),
            Proyectos.Values.Count(p => p.Vigente),
            docs.Where(d => d.Estado != EstadoDocumento.Baja).Select(d => d.IdInv).Distinct().Count(),
            docs.Where(d => d.Estado is EstadoDocumento.Error or EstadoDocumento.Pendiente).OrderBy(d => d.IdAct)
                .Select(d => new DocumentoParaRevisar(d.IdAct, d.IdInv, Proyectos.GetValueOrDefault(d.IdInv)?.Titulo,
                    d.NombreArchivo, d.Estado, d.Motivo, d.FechaActualizacion))
                .ToList(),
            Corridas.AsEnumerable().Reverse().Take(ultimasCorridas).ToList()));
    }

    public Task GuardarFichasAsync(IReadOnlyList<Chunk> fichas, IReadOnlyCollection<int> borrarIdInv, CancellationToken ct)
    {
        foreach (var id in borrarIdInv) Fichas.Remove(id);
        foreach (var f in fichas) Fichas[f.IdInv] = f;
        GuardadosFichas++;
        return Task.CompletedTask;
    }
}

/// <summary>Bloqueo que simula otra corrida en curso.</summary>
public sealed class BloqueoOcupado : IRunLock
{
    public IDisposable? IntentarAdquirir() => null;
}
