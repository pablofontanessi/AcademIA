using Academia.Domain;
using Academia.Infrastructure;
using Academia.Infrastructure.Persistencia;
using Academia.Ingestion;
using Academia.Ingestion.Extraccion;
using Academia.Ingestion.Fragmentacion;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Serilog;

// AcademIA - Ingestor (Fase 1).
//   Academia.Ingestor.exe              una corrida y termina (codigo de salida 0/1/2/3)
//   Academia.Ingestor.exe --vigilar    corre cada Ingesta:IntervaloVigilanciaSegundos hasta Ctrl+C
//   Academia.Ingestor.exe --migrar     crea/actualiza el esquema en PostgreSQL y termina
//   Academia.Ingestor.exe --revisar-extraccion [--Revision:Filtro=texto]
//                                      extrae las copias de los PDF a CarpetaDatos\revision (.txt + resumen.csv)
//   Academia.Ingestor.exe --revisar-fragmentos [--Revision:Filtro=texto]
//                                      fragmenta los informes y arma las fichas en CarpetaDatos\revision-fragmentos
// Cualquier valor de appsettings.json se puede pasar como --Seccion:Clave=valor
// o como variable de entorno Seccion__Clave (ej. ConnectionStrings__Indice).

var vigilar = args.Contains("--vigilar", StringComparer.OrdinalIgnoreCase);
var migrar = args.Contains("--migrar", StringComparer.OrdinalIgnoreCase);
var revisarExtraccion = args.Contains("--revisar-extraccion", StringComparer.OrdinalIgnoreCase);
var revisarFragmentos = args.Contains("--revisar-fragmentos", StringComparer.OrdinalIgnoreCase);
string[] modos = ["--vigilar", "--migrar", "--revisar-extraccion", "--revisar-fragmentos"];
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
builder.Services.AddSingleton<IContadorTokens>(sp =>
    new ContadorTokensBgeM3(sp.GetRequiredService<IOptions<OpcionesModelo>>().Value.RutaTokenizador));
builder.Services.AddSingleton(sp => new Fragmentador(
    sp.GetRequiredService<IContadorTokens>(), sp.GetRequiredService<IOptions<OpcionesFragmentacion>>().Value));
builder.Services.AddSingleton<RevisionFragmentacion>();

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

    if (revisarExtraccion)
    {
        // Control de calidad del Paso 2 sobre las copias internas; no usa la base.
        var salida = Path.Combine(opcionesIngesta.CarpetaDatos, "revision");
        var filtro = builder.Configuration["Revision:Filtro"];
        var errores = host.Services.GetRequiredService<RevisionExtraccion>()
            .Ejecutar(opcionesIngesta.CarpetaDocumentos, salida, filtro, CancellationToken.None);
        return errores == 0 ? (int)CodigoSalida.Ok : (int)CodigoSalida.ConErrores;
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
        var r = await EjecutarCorridaAsync(host.Services, ModoCorrida.Manual, cts.Token);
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
static async Task<ResultadoEjecucion> EjecutarCorridaAsync(IServiceProvider servicios, ModoCorrida modo, CancellationToken ct)
{
    await using var scope = servicios.CreateAsyncScope();
    var runner = scope.ServiceProvider.GetRequiredService<IngestionRunner>();
    return await runner.EjecutarAsync(modo, ct);
}
