using Academia.Domain;
using Academia.Infrastructure;
using Academia.Infrastructure.Persistencia;
using Academia.Ingestion;
using Academia.Ingestion.Embeddings;
using Academia.Ingestion.Extraccion;
using Academia.Ingestion.Fragmentacion;
using Academia.Ingestion.Indexacion;
using Academia.Ingestion.Reportes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Serilog;

// AcademIA - Ingestor (Fase 1).
//   Academia.Ingestor.exe              una corrida (sincroniza con MySQL e indexa lo pendiente) y termina (codigo de salida 0/1/2/3)
//   Academia.Ingestor.exe --reindexar  igual, pero rehace tambien los documentos ya indexados y todas las fichas
//                                      (despues de cambiar las reglas de limpieza/fragmentacion o el modelo)
//   Academia.Ingestor.exe --vigilar    corre cada Ingesta:IntervaloVigilanciaSegundos hasta Ctrl+C
//   Academia.Ingestor.exe --migrar     crea/actualiza el esquema en PostgreSQL y termina
//   Academia.Ingestor.exe --reporte [--Reporte:Corridas=20]
//                                      muestra el estado del indice y las ultimas corridas, y lo guarda en
//                                      CarpetaDatos\reportes\estado-indice.md (no procesa nada)
//   Academia.Ingestor.exe --revisar-extraccion [--Revision:Filtro=texto]
//                                      extrae las copias de los PDF a CarpetaDatos\revision (.txt + resumen.csv)
//   Academia.Ingestor.exe --revisar-fragmentos [--Revision:Filtro=texto]
//                                      fragmenta los informes y arma las fichas en CarpetaDatos\revision-fragmentos
//   Academia.Ingestor.exe --verificar-modelo
//                                      comprueba el modelo BGE-M3 contra los valores de referencia y mide la velocidad
//   Academia.Ingestor.exe --probar-busqueda [--Busqueda:Consultas="a|b"] [--Busqueda:MaxDocumentos=10] [--Busqueda:Archivos="363_|319_"]
//                                      vectoriza informes y fichas (con cache) y muestra los resultados de las consultas
// Cualquier valor de appsettings.json se puede pasar como --Seccion:Clave=valor
// o como variable de entorno Seccion__Clave (ej. ConnectionStrings__Indice).

var vigilar = args.Contains("--vigilar", StringComparer.OrdinalIgnoreCase);
var migrar = args.Contains("--migrar", StringComparer.OrdinalIgnoreCase);
var revisarExtraccion = args.Contains("--revisar-extraccion", StringComparer.OrdinalIgnoreCase);
var revisarFragmentos = args.Contains("--revisar-fragmentos", StringComparer.OrdinalIgnoreCase);
var verificarModelo = args.Contains("--verificar-modelo", StringComparer.OrdinalIgnoreCase);
var probarBusqueda = args.Contains("--probar-busqueda", StringComparer.OrdinalIgnoreCase);
var reindexar = args.Contains("--reindexar", StringComparer.OrdinalIgnoreCase);
var reporte = args.Contains("--reporte", StringComparer.OrdinalIgnoreCase);
string[] modos = ["--vigilar", "--migrar", "--revisar-extraccion", "--revisar-fragmentos", "--verificar-modelo", "--probar-busqueda", "--reindexar", "--reporte"];
var argsConfig = args.Where(a => !modos.Contains(a, StringComparer.OrdinalIgnoreCase)).ToArray();

var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
{
    Args = argsConfig,
    ContentRootPath = AppContext.BaseDirectory
});

var opcionesIngesta = builder.Configuration.GetSection(OpcionesIngesta.Seccion).Get<OpcionesIngesta>() ?? new OpcionesIngesta();

Log.Logger = new LoggerConfiguration()
    .ReadFrom.Configuration(builder.Configuration)
    .Enrich.FromLogContext()
    .WriteTo.Console(outputTemplate: "{Timestamp:HH:mm:ss} [{Level:u3}] {Message:lj}{NewLine}{Exception}")
    .WriteTo.File(Path.Combine(opcionesIngesta.CarpetaLogs, "ingesta-.log"),
        rollingInterval: RollingInterval.Day, retainedFileCountLimit: 60,
        outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss} [{Level:u3}] {Message:lj}{NewLine}{Exception}")
    .CreateLogger();

builder.Services.AddSerilog();
builder.Services.Configure<OpcionesIngesta>(builder.Configuration.GetSection(OpcionesIngesta.Seccion));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IRunLock>(sp => new FileRunLock(sp.GetRequiredService<IOptions<OpcionesIngesta>>().Value.RutaBloqueo));
builder.Services.AddScoped<IngestionRunner>();
builder.Services.AddSingleton<IExtractorTexto, ExtractorPdfPig>();
builder.Services.AddSingleton<RevisionExtraccion>();
builder.Services.Configure<OpcionesFragmentacion>(builder.Configuration.GetSection(OpcionesFragmentacion.Seccion));
builder.Services.Configure<OpcionesModelo>(builder.Configuration.GetSection(OpcionesModelo.Seccion));
builder.Services.AddSingleton(sp =>
    new ContadorTokensBgeM3(sp.GetRequiredService<IOptions<OpcionesModelo>>().Value.RutaTokenizador));
builder.Services.AddSingleton<IContadorTokens>(sp => sp.GetRequiredService<ContadorTokensBgeM3>());
builder.Services.AddSingleton(sp => new GeneradorEmbeddingsBgeM3(
    sp.GetRequiredService<ContadorTokensBgeM3>(), sp.GetRequiredService<IOptions<OpcionesModelo>>().Value));
builder.Services.AddSingleton<IGeneradorEmbeddings>(sp => sp.GetRequiredService<GeneradorEmbeddingsBgeM3>());
builder.Services.AddSingleton<VerificacionModelo>();
builder.Services.AddSingleton<PruebaBusqueda>();
builder.Services.AddSingleton(sp => new Fragmentador(
    sp.GetRequiredService<IContadorTokens>(), sp.GetRequiredService<IOptions<OpcionesFragmentacion>>().Value));
builder.Services.AddSingleton<RevisionFragmentacion>();
// Paso 5. El modelo, el tokenizador y el cache se piden recien cuando hacen falta (Func): una corrida sin novedades
// no los carga, y si falta el modelo la sincronizacion del Paso 1 igual se hace.
builder.Services.AddSingleton<Func<IContadorTokens>>(sp => () => sp.GetRequiredService<IContadorTokens>());
builder.Services.AddSingleton<Func<Fragmentador>>(sp => () => sp.GetRequiredService<Fragmentador>());
builder.Services.AddSingleton<Func<IGeneradorEmbeddings>>(sp => () => sp.GetRequiredService<IGeneradorEmbeddings>());
builder.Services.AddSingleton<Func<CacheEmbeddings>>(sp => () => new CacheEmbeddings(
    sp.GetRequiredService<IOptions<OpcionesIngesta>>().Value.RutaCacheEmbeddings));
builder.Services.AddScoped<IIndexador, Indexador>();

try
{
    builder.Services.AgregarInfraestructura(builder.Configuration);
}
catch (InvalidOperationException e)
{
    Log.Error("Configuracion invalida: {Mensaje}", e.Message);
    await Log.CloseAndFlushAsync();
    return (int)CodigoSalida.Fallida;
}

using var host = builder.Build();

try
{
    if (migrar)
    {
        await using var scope = host.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AcademiaDbContext>();
        Log.Information("Aplicando migraciones en PostgreSQL...");
        await db.Database.MigrateAsync();
        Log.Information("Esquema actualizado.");
        return (int)CodigoSalida.Ok;
    }

    if (reporte)
    {
        // Paso 6: solo lee PostgreSQL.
        await using var scope = host.Services.CreateAsyncScope();
        var repo = scope.ServiceProvider.GetRequiredService<IRepositorioIndice>();
        var reloj = host.Services.GetRequiredService<TimeProvider>();
        var estado = await repo.ObtenerEstadoAsync(builder.Configuration.GetValue("Reporte:Corridas", 20), CancellationToken.None);
        var texto = Reporte.DeEstado(estado, reloj.GetUtcNow().UtcDateTime, reloj.LocalTimeZone);
        var ruta = new EscritorReportes(opcionesIngesta.CarpetaReportes).EscribirEstado(texto);
        Console.WriteLine(texto);
        Log.Information("Reporte guardado en {Ruta}", ruta);
        return estado.Cantidad(EstadoDocumento.Error) > 0 ? (int)CodigoSalida.ConErrores : (int)CodigoSalida.Ok;
    }

    if (revisarExtraccion)
    {
        // Control de calidad del Paso 2 sobre las copias internas; no usa la base.
        var salida = Path.Combine(opcionesIngesta.CarpetaDatos, "revision");
        var filtro = builder.Configuration["Revision:Filtro"];
        var errores = host.Services.GetRequiredService<RevisionExtraccion>()
            .Ejecutar(opcionesIngesta.CarpetaDocumentos, salida, filtro, CancellationToken.None);
        return errores == 0 ? (int)CodigoSalida.Ok : (int)CodigoSalida.ConErrores;
    }

    if (verificarModelo)
    {
        var ok = host.Services.GetRequiredService<VerificacionModelo>().Ejecutar(CancellationToken.None);
        return ok ? (int)CodigoSalida.Ok : (int)CodigoSalida.Fallida;
    }

    if (probarBusqueda)
    {
        // Prueba del Paso 4 antes de indexar: lee documentos y proyectos de PostgreSQL, no escribe en la base.
        await using var scope = host.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AcademiaDbContext>();
        var documentos = await db.Documentos.AsNoTracking().Include(d => d.Proyecto)
            .Where(d => d.Estado == EstadoDocumento.Pendiente || d.Estado == EstadoDocumento.Indexado)
            .ToListAsync();
        var proyectos = await db.Proyectos.AsNoTracking().ToListAsync();
        var consultas = (builder.Configuration["Busqueda:Consultas"]
                         ?? "turismo rural|violencia de género|inteligencia artificial en la educación|seguros y crecimiento económico")
            .Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var conInforme = documentos.Select(d => d.IdInv).ToHashSet();
        var maxDocumentos = builder.Configuration.GetValue("Busqueda:MaxDocumentos", 10);
        // Busqueda:Archivos="363_|319_" elige informes por el comienzo del nombre de la copia (id_act).
        var archivos = builder.Configuration["Busqueda:Archivos"]?.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (archivos is { Length: > 0 })
            documentos = documentos.Where(d => d.RutaCopia is not null
                && archivos.Any(a => Path.GetFileName(d.RutaCopia).StartsWith(a, StringComparison.OrdinalIgnoreCase))).ToList();
        var cache = new CacheEmbeddings(opcionesIngesta.RutaCacheEmbeddings);
        host.Services.GetRequiredService<PruebaBusqueda>().Ejecutar(documentos, proyectos, conInforme, consultas, maxDocumentos, cache,
            Path.Combine(opcionesIngesta.CarpetaDatos, "revision-busqueda"), CancellationToken.None);
        return (int)CodigoSalida.Ok;
    }

    if (revisarFragmentos)
    {
        // Control de calidad del Paso 3: lee documentos y proyectos de PostgreSQL, no escribe en la base.
        await using var scope = host.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AcademiaDbContext>();
        var documentos = await db.Documentos.AsNoTracking().Include(d => d.Proyecto)
            .Where(d => d.Estado == EstadoDocumento.Pendiente || d.Estado == EstadoDocumento.Indexado)
            .ToListAsync();
        var proyectos = await db.Proyectos.AsNoTracking().ToListAsync();
        var salida = Path.Combine(opcionesIngesta.CarpetaDatos, "revision-fragmentos");
        var errores = host.Services.GetRequiredService<RevisionFragmentacion>()
            .Ejecutar(documentos, proyectos, salida, builder.Configuration["Revision:Filtro"], CancellationToken.None);
        return errores == 0 ? (int)CodigoSalida.Ok : (int)CodigoSalida.ConErrores;
    }

    var problemas = opcionesIngesta.Validar();
    if (problemas.Count > 0)
    {
        foreach (var p in problemas) Log.Error("Configuracion invalida: {Problema}", p);
        return (int)CodigoSalida.Fallida;
    }

    using var cts = new CancellationTokenSource();
    Console.CancelKeyPress += (_, e) =>
    {
        e.Cancel = true;
        Log.Information("Deteniendo... (se termina el archivo en curso)");
        cts.Cancel();
    };

    if (!vigilar)
    {
        var r = await EjecutarCorridaAsync(host.Services, ModoCorrida.Manual, cts.Token, reindexar);
        return (int)r.Codigo;
    }

    Log.Information("Modo vigilancia: se consulta el sistema cada {Segundos} s. Ctrl+C para salir.", opcionesIngesta.IntervaloVigilanciaSegundos);
    var intervalo = TimeSpan.FromSeconds(opcionesIngesta.IntervaloVigilanciaSegundos);
    while (!cts.IsCancellationRequested)
    {
        try
        {
            await EjecutarCorridaAsync(host.Services, ModoCorrida.Vigilancia, cts.Token);
            await Task.Delay(intervalo, cts.Token);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            break;
        }
    }
    return (int)CodigoSalida.Ok;
}
catch (Exception e)
{
    Log.Fatal(e, "Fallo inesperado del ingestor.");
    return (int)CodigoSalida.Fallida;
}
finally
{
    await Log.CloseAndFlushAsync();
}

// Un scope (y un DbContext) nuevo por corrida, para no acumular entidades en modo vigilancia.
static async Task<ResultadoEjecucion> EjecutarCorridaAsync(IServiceProvider servicios, ModoCorrida modo, CancellationToken ct,
    bool reindexar = false)
{
    await using var scope = servicios.CreateAsyncScope();
    var runner = scope.ServiceProvider.GetRequiredService<IngestionRunner>();
    return await runner.EjecutarAsync(modo, ct, reindexar);
}
