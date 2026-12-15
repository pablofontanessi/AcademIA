using System.Text.Json;
using System.Text.Json.Serialization;
using Academia.Api;
using Academia.Chat;
using Academia.Infrastructure;
using Serilog;

// AcademIA - API de busqueda (Fase 2). Solo lectura sobre el indice de PostgreSQL.
// Escucha en http://localhost:5080 (Urls en appsettings.json). Las contrasenas van en variables de entorno
// (ConnectionStrings__Indice), igual que en el ingestor. Documentacion OpenAPI en /openapi/v1.json.

var builder = WebApplication.CreateBuilder(args);

var carpetaDatos = builder.Configuration["Ingesta:CarpetaDatos"] ?? @"C:\AcademIA\datos";
builder.Services.AddSerilog((servicios, log) => log
    .ReadFrom.Configuration(builder.Configuration)
    .Enrich.FromLogContext()
    .WriteTo.Console(outputTemplate: "{Timestamp:HH:mm:ss} [{Level:u3}] {Message:lj}{NewLine}{Exception}")
    .WriteTo.File(Path.Combine(carpetaDatos, "logs", "api-.log"), rollingInterval: RollingInterval.Day, retainedFileCountLimit: 60,
        outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss} [{Level:u3}] {Message:lj}{NewLine}{Exception}"));

builder.Services.Configure<OpcionesApi>(builder.Configuration.GetSection(OpcionesApi.Seccion));
builder.Services.AgregarIndice(builder.Configuration);
builder.Services.AgregarModeloEmbeddings(builder.Configuration);
builder.Services.AgregarBusqueda(builder.Configuration);
builder.Services.AgregarChat(builder.Configuration);
builder.Services.AddSingleton<EstadoModelo>();
builder.Services.AddHostedService<PrecargaModelo>();

builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
    o.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
});
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ManejadorErrores>();
builder.Services.AddOpenApi();

// CORS solo si se configuran origenes: el chat del sitio PHP (sactin/academia.php) llama desde el navegador a /api/chat (POST, JSON).
var origenes = builder.Configuration.GetSection($"{OpcionesApi.Seccion}:OrigenesPermitidos").Get<string[]>() ?? [];
if (origenes.Length > 0)
    builder.Services.AddCors(o => o.AddDefaultPolicy(p => p.WithOrigins(origenes).WithMethods("GET", "POST").WithHeaders("Content-Type", "X-Api-Key")));

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseSerilogRequestLogging(o =>
{
    o.MessageTemplate = "{RequestMethod} {RequestPath}{QueryString} -> {StatusCode} en {Elapsed:0} ms";
    o.EnrichDiagnosticContext = (diag, http) => diag.Set("QueryString", http.Request.QueryString.Value ?? "");
});
if (origenes.Length > 0) app.UseCors();

app.MapOpenApi();
app.MapearApi();
app.MapGet("/", () => Results.Redirect("/api/estado")).ExcludeFromDescription();

app.Run();

/// <summary>Para las pruebas de integracion (WebApplicationFactory).</summary>
public partial class Program;
