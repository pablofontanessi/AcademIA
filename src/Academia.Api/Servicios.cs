using System.Diagnostics;
using Academia.Ingestion.Embeddings;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Academia.Api;

/// <summary>Seccion "Api" de appsettings.json.</summary>
public sealed class OpcionesApi
{
    public const string Seccion = "Api";

    /// <summary>
    /// Si tiene valor, cada pedido a /api (salvo /api/estado) tiene que traer el encabezado X-Api-Key con esta clave.
    /// Vacia = sin clave (la API escucha solo en localhost).
    /// </summary>
    public string Clave { get; set; } = "";

    /// <summary>Origenes que pueden llamar desde un navegador (CORS), por ejemplo "http://localhost". Vacio = ninguno.</summary>
    public string[] OrigenesPermitidos { get; set; } = [];

    /// <summary>Carga el modelo al iniciar (unos 8 s), para que la primera consulta no tarde.</summary>
    public bool PrecargarModelo { get; set; } = true;
}

/// <summary>Si el modelo de embeddings ya esta cargado (lo informa /api/estado).</summary>
public sealed class EstadoModelo
{
    public bool Cargado { get; set; }
    public string? Error { get; set; }
    public double? SegundosCarga { get; set; }
}

/// <summary>Carga el modelo en segundo plano al iniciar la API.</summary>
public sealed class PrecargaModelo(
    Func<IGeneradorEmbeddings> generador,
    EstadoModelo estado,
    IOptions<OpcionesApi> opciones,
    ILogger<PrecargaModelo> log) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken ct)
    {
        if (!opciones.Value.PrecargarModelo) return Task.CompletedTask;
        return Task.Run(() =>
        {
            var cronometro = Stopwatch.StartNew();
            try
            {
                generador().Generar(["precarga"], ct);
                estado.Cargado = true;
                estado.SegundosCarga = Math.Round(cronometro.Elapsed.TotalSeconds, 1);
                log.LogInformation("Modelo cargado en {Segundos} s.", estado.SegundosCarga);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                estado.Error = e.GetBaseException().Message;
                log.LogError(e, "No se pudo cargar el modelo de embeddings.");
            }
        }, ct);
    }
}

/// <summary>
/// Errores como "problem details" (RFC 9457), con mensajes en castellano y sin detalles internos:
/// 503 si no responde PostgreSQL o falta el modelo; 500 para lo demas.
/// </summary>
public sealed class ManejadorErrores(IProblemDetailsService problemas, ILogger<ManejadorErrores> log) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext http, Exception e, CancellationToken ct)
    {
        var modelo = Cadena(e).OfType<Academia.Chat.ModeloNoDisponibleException>().FirstOrDefault();
        var (estado, titulo, detalle) =
            modelo is not null
                ? (StatusCodes.Status503ServiceUnavailable, "Modelo de lenguaje no disponible", modelo.Message)
            : Cadena(e).Any(x => x is NpgsqlException or TimeoutException)
                ? (StatusCodes.Status503ServiceUnavailable, "Índice no disponible", "No se pudo consultar la base del índice (PostgreSQL). Revisar que esté iniciada.")
            : Cadena(e).Any(x => x is FileNotFoundException)
                ? (StatusCodes.Status503ServiceUnavailable, "Modelo no disponible", "No se encontraron los archivos del modelo de embeddings (Modelo:Carpeta).")
            : (StatusCodes.Status500InternalServerError, "Error interno", "Ocurrió un error inesperado. Ver el log de la API.");
        log.LogError(e, "Error en {Metodo} {Ruta}", http.Request.Method, http.Request.Path);
        http.Response.StatusCode = estado;
        return await problemas.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = http,
            Exception = e,
            ProblemDetails = new ProblemDetails { Status = estado, Title = titulo, Detail = detalle }
        });
    }

    /// <summary>La excepcion y sus internas (EF envuelve los errores de conexion de Npgsql).</summary>
    private static IEnumerable<Exception> Cadena(Exception? e)
    {
        for (; e is not null; e = e.InnerException) yield return e;
    }
}
