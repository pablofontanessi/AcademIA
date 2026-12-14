using System.Security.Cryptography;
using System.Text;
using Academia.Chat;
using Academia.Infrastructure.Busqueda;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Options;

namespace Academia.Api;

/// <summary>Respuesta de /api/buscar.</summary>
/// <param name="SinEvidencia">True si ningun proyecto alcanza el umbral: el chat tiene que decir que no encontro y no inventar.</param>
/// <param name="Mensaje">Texto para mostrar cuando no hay evidencia.</param>
public sealed record RespuestaBusqueda(
    string Consulta,
    FiltrosBusqueda Filtros,
    bool SinEvidencia,
    string? Mensaje,
    float MejorSimilitud,
    int Milisegundos,
    IReadOnlyList<ProyectoEncontrado> Proyectos);

/// <summary>Respuesta de /api/proyectos/{id}/relacionados.</summary>
public sealed record RespuestaRelacionados(
    int IdInv,
    bool SinEvidencia,
    string? Mensaje,
    int Milisegundos,
    IReadOnlyList<ProyectoEncontrado> Proyectos);

/// <summary>Respuesta de /api/estado.</summary>
/// <param name="Chat">Proveedor y modelo de lenguaje del chat (Fase 3).</param>
public sealed record RespuestaEstado(string Version, bool ModeloCargado, string? ErrorModelo, EstadoServicio Indice, EstadoChat Chat);

public sealed record EstadoChat(string Proveedor, string Modelo);

/// <summary>Cuerpo de POST /api/chat.</summary>
/// <param name="Historial">Mensajes anteriores de la conversacion (rol "usuario" o "asistente"), para preguntas de seguimiento.</param>
public sealed record PedidoChat(string? Pregunta, IReadOnlyList<MensajeChat>? Historial, FiltrosPedido? Filtros);

public sealed record FiltrosPedido(string? Carrera, int? AnioDesde, int? AnioHasta, string? Autor, string? Tipo, bool? SoloConInforme);

/// <summary>
/// Endpoints de la API de busqueda (Fase 2). Solo lectura. Los consume el chat (Fase 3) y, mas adelante, el sitio PHP.
/// </summary>
public static class Rutas
{
    public const int MaximoResultados = 20;
    public const int LargoMaximoConsulta = 500;
    public const int LargoMaximoPregunta = 1000;
    public const int MaximoHistorial = 20;

    public const string SinEvidencia =
        "No se encontraron investigaciones sobre ese tema en el repositorio. Probar con otras palabras o con menos filtros.";
    public const string SinRelacionados =
        "No hay otros proyectos suficientemente parecidos para recomendar.";

    public static void MapearApi(this WebApplication app)
    {
        var api = app.MapGroup("/api").WithTags("AcademIA");

        // Sin clave: sirve para saber si la API esta viva.
        api.MapGet("/estado", EstadoAsync)
            .WithSummary("Estado de la API, del modelo y del índice.");

        var protegida = api.MapGroup("").AddEndpointFilter(ValidarClave);

        protegida.MapGet("/buscar", BuscarAsync)
            .WithSummary("Busca investigaciones por consulta libre (CU-01, CU-03) con filtros opcionales (CU-02).");
        protegida.MapGet("/proyectos/{idInv:int}", ProyectoAsync)
            .WithSummary("Ficha completa de un proyecto con sus informes finales y secciones (CU-04, CU-06).");
        protegida.MapGet("/proyectos/{idInv:int}/relacionados", RelacionadosAsync)
            .WithSummary("Proyectos relacionados con uno dado (CU-05).");
        protegida.MapGet("/fragmentos/{chunkId:long}/contexto", ContextoAsync)
            .WithSummary("Un fragmento con las páginas completas donde aparece (ventana ampliada para el chat).");
        protegida.MapGet("/informes/{documentoId:guid}/paginas", PaginasAsync)
            .WithSummary("Texto de un rango de páginas de un informe (hasta 30), para resumirlo (CU-04).");
        protegida.MapGet("/filtros", FiltrosAsync)
            .WithSummary("Valores disponibles para filtrar: carreras, tipos de proyecto y años (CU-02).");

        // Fase 3: chat con un modelo de lenguaje (local o en la nube, segun Chat:Proveedor).
        protegida.MapPost("/chat", ChatAsync)
            .WithSummary("Responde una pregunta sobre las investigaciones, citando las fuentes (CU-01, CU-02, CU-03).");
        protegida.MapPost("/proyectos/{idInv:int}/resumen", ResumenAsync)
            .WithSummary("Resume un proyecto a partir de su informe final: objetivo, metodología, resultados y conclusiones (CU-04).");
    }

    private static async Task<RespuestaEstado> EstadoAsync(IConsultasIndice consultas, EstadoModelo modelo, IModeloLenguaje lenguaje,
        CancellationToken ct) =>
        new(typeof(Rutas).Assembly.GetName().Version?.ToString(3) ?? "", modelo.Cargado, modelo.Error, await consultas.EstadoAsync(ct),
            new EstadoChat(lenguaje.Proveedor, lenguaje.Modelo));

    private static async Task<Results<Ok<RespuestaChat>, ValidationProblem>> ChatAsync(
        PedidoChat pedido, AsistenteInvestigaciones asistente, CancellationToken ct)
    {
        var errores = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(pedido.Pregunta)) errores["pregunta"] = ["Falta la pregunta."];
        else if (pedido.Pregunta.Length > LargoMaximoPregunta) errores["pregunta"] = [$"La pregunta no puede superar {LargoMaximoPregunta} caracteres."];
        if (pedido.Historial is { Count: > MaximoHistorial }) errores["historial"] = [$"Se aceptan hasta {MaximoHistorial} mensajes anteriores."];
        if (pedido.Historial?.Any(m => m.Rol is not (MensajeChat.Usuario or MensajeChat.Asistente)) == true)
            errores["historial"] = ["El rol de cada mensaje tiene que ser \"usuario\" o \"asistente\"."];
        var f = pedido.Filtros;
        if (f?.AnioDesde > f?.AnioHasta) errores["filtros.anioDesde"] = ["anioDesde no puede ser mayor que anioHasta."];
        if (errores.Count > 0) return TypedResults.ValidationProblem(errores);

        var filtros = f is null ? null
            : new FiltrosBusqueda(Vacio(f.Carrera), f.AnioDesde, f.AnioHasta, Vacio(f.Autor), Vacio(f.Tipo), f.SoloConInforme ?? false);
        return TypedResults.Ok(await asistente.PreguntarAsync(pedido.Pregunta!, pedido.Historial, filtros, ct));
    }

    private static async Task<Results<Ok<ResumenProyecto>, ProblemHttpResult>> ResumenAsync(
        int idInv, AsistenteInvestigaciones asistente, CancellationToken ct) =>
        await asistente.ResumirAsync(idInv, ct) is { } r
            ? TypedResults.Ok(r)
            : NoEncontrado($"No existe el proyecto {idInv}.");

    private static async Task<Results<Ok<RespuestaBusqueda>, ValidationProblem>> BuscarAsync(
        IBuscador buscador, CancellationToken ct,
        string? q, string? carrera, int? anioDesde, int? anioHasta, string? autor, string? tipo, bool? soloConInforme, int? max)
    {
        var errores = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(q)) errores["q"] = ["Falta la consulta (q)."];
        else if (q.Length > LargoMaximoConsulta) errores["q"] = [$"La consulta no puede superar {LargoMaximoConsulta} caracteres."];
        ValidarMaximo(max, errores);
        if (anioDesde > anioHasta) errores["anioDesde"] = ["anioDesde no puede ser mayor que anioHasta."];
        if (errores.Count > 0) return TypedResults.ValidationProblem(errores);

        var filtros = new FiltrosBusqueda(Vacio(carrera), anioDesde, anioHasta, Vacio(autor), Vacio(tipo), soloConInforme ?? false);
        var r = await buscador.BuscarAsync(q!.Trim(), filtros, max ?? 5, ct);
        return TypedResults.Ok(new RespuestaBusqueda(q.Trim(), filtros, r.SinEvidencia, r.SinEvidencia ? SinEvidencia : null,
            r.MejorSimilitud, (int)r.Duracion.TotalMilliseconds, r.Proyectos));
    }

    private static async Task<Results<Ok<RespuestaRelacionados>, ProblemHttpResult, ValidationProblem>> RelacionadosAsync(
        int idInv, IBuscador buscador, CancellationToken ct, int? max)
    {
        var errores = new Dictionary<string, string[]>();
        ValidarMaximo(max, errores);
        if (errores.Count > 0) return TypedResults.ValidationProblem(errores);
        try
        {
            var r = await buscador.RelacionadosAsync(idInv, max ?? 5, ct);
            return TypedResults.Ok(new RespuestaRelacionados(idInv, r.SinEvidencia, r.SinEvidencia ? SinRelacionados : null,
                (int)r.Duracion.TotalMilliseconds, r.Proyectos));
        }
        catch (ProyectoNoEncontradoException e)
        {
            return NoEncontrado(e.Message);
        }
    }

    private static async Task<Results<Ok<DetalleProyecto>, ProblemHttpResult>> ProyectoAsync(
        int idInv, IConsultasIndice consultas, CancellationToken ct) =>
        await consultas.ProyectoAsync(idInv, ct) is { } p
            ? TypedResults.Ok(p)
            : NoEncontrado($"No existe el proyecto {idInv}.");

    private static async Task<Results<Ok<ContextoFragmento>, ProblemHttpResult>> ContextoAsync(
        long chunkId, IConsultasIndice consultas, CancellationToken ct, int? paginasAlrededor) =>
        await consultas.ContextoAsync(chunkId, paginasAlrededor ?? 0, ct) is { } c
            ? TypedResults.Ok(c)
            : NoEncontrado($"No existe el fragmento {chunkId} o ya no es consultable.");

    private static async Task<Results<Ok<PaginasDocumento>, ProblemHttpResult, ValidationProblem>> PaginasAsync(
        Guid documentoId, IConsultasIndice consultas, CancellationToken ct, int? desde, int? hasta)
    {
        var d = desde ?? 1;
        var h = hasta ?? d + ConsultasIndice.MaximoPaginas - 1;
        if (d < 1 || h < d)
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["desde"] = ["Rango de páginas inválido."] });
        if (h - d + 1 > ConsultasIndice.MaximoPaginas)
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
                { ["hasta"] = [$"Se pueden pedir hasta {ConsultasIndice.MaximoPaginas} páginas por vez."] });
        return await consultas.PaginasAsync(documentoId, d, h, ct) is { } p
            ? TypedResults.Ok(p)
            : NoEncontrado($"No existe el informe {documentoId} o ya no es consultable.");
    }

    private static Task<ValoresFiltros> FiltrosAsync(IConsultasIndice consultas, CancellationToken ct) => consultas.FiltrosAsync(ct);

    // ---------------------------------------------------------------- auxiliares

    private static void ValidarMaximo(int? max, Dictionary<string, string[]> errores)
    {
        if (max is < 1 or > MaximoResultados) errores["max"] = [$"max tiene que estar entre 1 y {MaximoResultados}."];
    }

    private static ProblemHttpResult NoEncontrado(string detalle) =>
        TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "No encontrado", detail: detalle);

    private static string? Vacio(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    /// <summary>Si Api:Clave tiene valor, exige el encabezado X-Api-Key (comparacion en tiempo constante).</summary>
    private static async ValueTask<object?> ValidarClave(EndpointFilterInvocationContext ctx, EndpointFilterDelegate siguiente)
    {
        var clave = ctx.HttpContext.RequestServices.GetRequiredService<IOptions<OpcionesApi>>().Value.Clave;
        if (string.IsNullOrEmpty(clave)) return await siguiente(ctx);
        var recibida = ctx.HttpContext.Request.Headers["X-Api-Key"].ToString();
        var ok = CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(recibida), Encoding.UTF8.GetBytes(clave));
        return ok ? await siguiente(ctx) : TypedResults.Problem(statusCode: StatusCodes.Status401Unauthorized,
            title: "Clave inválida", detail: "Falta el encabezado X-Api-Key o la clave no es correcta.");
    }
}
