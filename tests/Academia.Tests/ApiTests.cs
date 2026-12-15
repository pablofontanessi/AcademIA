using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Academia.Chat;
using Academia.Domain;
using Academia.Infrastructure.Busqueda;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace Academia.Tests;

/// <summary>Fase 2: la API de busqueda con el buscador y las consultas reemplazados por falsos (sin PostgreSQL ni modelo).</summary>
public class ApiTests : IDisposable
{
    private readonly string _datos = Path.Combine(Path.GetTempPath(), "academia-tests", Guid.NewGuid().ToString("N"));
    private readonly BuscadorFalso _buscador = new();
    private readonly ConsultasFalsas _consultas = new();
    private readonly AsistenteTests.ModeloFalso _modelo = new();
    private Exception? _fallaModelo;

    public void Dispose()
    {
        try { Directory.Delete(_datos, true); } catch (IOException) { }
    }

    private HttpClient Cliente(string? clave = null, string? origen = null)
    {
        var fabrica = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseSetting("Ingesta:CarpetaDatos", _datos);
            if (origen is not null) b.UseSetting("Api:OrigenesPermitidos:0", origen);
            b.UseSetting("Api:PrecargarModelo", "false");
            b.UseSetting("Api:Clave", clave ?? "");
            b.ConfigureServices(s =>
            {
                s.RemoveAll<IBuscador>();
                s.RemoveAll<IConsultasIndice>();
                s.AddSingleton<IBuscador>(_buscador);
                s.AddSingleton<IConsultasIndice>(_consultas);
                s.RemoveAll<IModeloLenguaje>();
                s.AddSingleton<IModeloLenguaje>(_ => _fallaModelo is null ? _modelo : new ModeloQueFalla(_fallaModelo));
            });
        });
        return fabrica.CreateClient();
    }

    [Fact]
    public async Task Estado_responde_sin_clave()
    {
        var r = await Cliente(clave: "secreta").GetFromJsonAsync<JsonElement>("/api/estado");

        Assert.False(r.GetProperty("modeloCargado").GetBoolean());
        Assert.Equal(73, r.GetProperty("indice").GetProperty("informesIndexados").GetInt32());
    }

    [Fact]
    public async Task Buscar_pasa_los_filtros_y_devuelve_json_en_camelCase()
    {
        var r = await Cliente().GetFromJsonAsync<JsonElement>(
            "/api/buscar?q=%20turismo%20rural%20&carrera=psicologia&anioDesde=2015&soloConInforme=true&max=3");

        Assert.Equal("turismo rural", _buscador.UltimaConsulta);
        Assert.Equal(new FiltrosBusqueda("psicologia", 2015, null, null, null, true), _buscador.UltimosFiltros);
        Assert.Equal(3, _buscador.UltimoMaximo);
        Assert.False(r.GetProperty("sinEvidencia").GetBoolean());
        Assert.False(r.TryGetProperty("mensaje", out _)); // los null no se escriben
        Assert.False(r.GetProperty("filtros").TryGetProperty("vacios", out _));
        var fragmento = r.GetProperty("proyectos")[0].GetProperty("fragmentos")[0];
        Assert.Equal("fragmento", fragmento.GetProperty("tipo").GetString());
        Assert.Equal(42, fragmento.GetProperty("chunkId").GetInt64());
        Assert.EndsWith("#page=7", fragmento.GetProperty("enlace").GetString());
    }

    [Fact]
    public async Task Sin_evidencia_trae_el_mensaje_para_el_usuario()
    {
        _buscador.Resultado = new ResultadoBusqueda([], true, 0.43f, [], TimeSpan.FromMilliseconds(120));

        var r = await Cliente().GetFromJsonAsync<JsonElement>("/api/buscar?q=receta%20de%20alfajores");

        Assert.True(r.GetProperty("sinEvidencia").GetBoolean());
        Assert.Contains("No se encontraron", r.GetProperty("mensaje").GetString());
        Assert.Equal(120, r.GetProperty("milisegundos").GetInt32());
    }

    [Theory]
    [InlineData("/api/buscar", "q")]
    [InlineData("/api/buscar?q=x&max=50", "max")]
    [InlineData("/api/buscar?q=x&anioDesde=2020&anioHasta=2010", "anioDesde")]
    [InlineData("/api/informes/7d0b3f7e-0000-0000-0000-000000000001/paginas?desde=1&hasta=40", "hasta")]
    public async Task Valida_los_parametros(string url, string campo)
    {
        var r = await Cliente().GetAsync(url);

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        var problema = await r.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(problema.GetProperty("errors").TryGetProperty(campo, out _));
    }

    [Theory]
    [InlineData("/api/proyectos/999")]
    [InlineData("/api/proyectos/999/relacionados")]
    [InlineData("/api/fragmentos/999/contexto")]
    [InlineData("/api/informes/7d0b3f7e-0000-0000-0000-000000000001/paginas")]
    public async Task Lo_que_no_existe_da_404_con_problem_details(string url)
    {
        var r = await Cliente().GetAsync(url);

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
        Assert.Equal("application/problem+json", r.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Detalle_de_proyecto_y_contexto_de_fragmento()
    {
        var cliente = Cliente();

        var p = await cliente.GetFromJsonAsync<JsonElement>("/api/proyectos/112");
        var c = await cliente.GetFromJsonAsync<JsonElement>("/api/fragmentos/42/contexto?paginasAlrededor=1");

        Assert.Equal("Finalizado, con informe final.", p.GetProperty("estado").GetString());
        Assert.Equal(5, p.GetProperty("informes")[0].GetProperty("secciones")[0].GetProperty("pagina").GetInt32());
        Assert.Equal(1, _consultas.UltimasPaginasAlrededor);
        Assert.Equal(2, c.GetProperty("paginas").GetArrayLength());
    }

    [Fact]
    public async Task Con_clave_configurada_exige_el_encabezado()
    {
        var cliente = Cliente(clave: "secreta");

        var sin = await cliente.GetAsync("/api/buscar?q=turismo");
        var mal = await cliente.SendAsync(Pedido("/api/buscar?q=turismo", "otra"));
        var bien = await cliente.SendAsync(Pedido("/api/buscar?q=turismo", "secreta"));

        Assert.Equal(HttpStatusCode.Unauthorized, sin.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, mal.StatusCode);
        Assert.Equal(HttpStatusCode.OK, bien.StatusCode);
    }

    [Fact]
    public async Task Si_la_base_no_responde_da_503()
    {
        _buscador.Falla = new InvalidOperationException("transient", new NpgsqlException("Failed to connect to 127.0.0.1:5432"));

        var r = await Cliente().GetAsync("/api/buscar?q=turismo");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, r.StatusCode);
        var problema = await r.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Índice no disponible", problema.GetProperty("title").GetString());
        Assert.DoesNotContain("127.0.0.1", await r.Content.ReadAsStringAsync()); // sin detalles internos
    }

    [Fact]
    public async Task Publica_la_descripcion_openapi()
    {
        var r = await Cliente().GetFromJsonAsync<JsonElement>("/openapi/v1.json");

        var rutas = r.GetProperty("paths").EnumerateObject().Select(p => p.Name).ToList();
        Assert.Contains("/api/buscar", rutas);
        Assert.Contains("/api/proyectos/{idInv}/relacionados", rutas);
    }

    [Fact]
    public async Task Chat_responde_con_las_fuentes_citadas()
    {
        _modelo.Respuesta = "Hay un proyecto sobre turismo rural en Ramona [1].";

        var r = await Cliente().PostAsJsonAsync("/api/chat", new { pregunta = "¿Hay algo sobre turismo rural?", filtros = new { carrera = "turismo" } });
        var json = await r.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("Hay un proyecto sobre turismo rural en Ramona [1].", json.GetProperty("respuesta").GetString());
        Assert.True(json.GetProperty("fuentes")[0].GetProperty("citada").GetBoolean());
        Assert.Equal("turismo", _buscador.UltimosFiltros!.Carrera);
    }

    [Theory]
    [InlineData("""{}""", "pregunta")]
    [InlineData("""{"pregunta":"x","historial":[{"rol":"sistema","texto":"y"}]}""", "historial")]
    [InlineData("""{"pregunta":"x","filtros":{"anioDesde":2020,"anioHasta":2010}}""", "filtros.anioDesde")]
    public async Task Chat_valida_el_pedido(string cuerpo, string campo)
    {
        var r = await Cliente().PostAsync("/api/chat", new StringContent(cuerpo, System.Text.Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.True((await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors").TryGetProperty(campo, out _));
    }

    [Fact]
    public async Task Chat_sin_modelo_da_503_con_la_indicacion()
    {
        _fallaModelo = new ModeloNoDisponibleException("No responde el modelo local en http://127.0.0.1:8081/v1. Iniciarlo con iniciar-modelo-local.ps1.");

        var r = await Cliente().PostAsJsonAsync("/api/chat", new { pregunta = "¿Hay algo sobre turismo rural?" });
        var problema = await r.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.ServiceUnavailable, r.StatusCode);
        Assert.Equal("Modelo de lenguaje no disponible", problema.GetProperty("title").GetString());
        Assert.Contains("iniciar-modelo-local", problema.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task El_chat_del_sitio_puede_llamar_desde_el_navegador()
    {
        // Pedido previo (preflight) que hace el navegador antes del POST con JSON desde http://localhost (sactin/academia.php).
        var previo = new HttpRequestMessage(HttpMethod.Options, "/api/chat");
        previo.Headers.Add("Origin", "http://localhost");
        previo.Headers.Add("Access-Control-Request-Method", "POST");
        previo.Headers.Add("Access-Control-Request-Headers", "content-type");

        var permitido = await Cliente(origen: "http://localhost").SendAsync(previo);
        var otro = new HttpRequestMessage(HttpMethod.Options, "/api/chat");
        otro.Headers.Add("Origin", "http://otro-sitio.com");
        otro.Headers.Add("Access-Control-Request-Method", "POST");
        var rechazado = await Cliente(origen: "http://localhost").SendAsync(otro);

        Assert.Equal("http://localhost", permitido.Headers.GetValues("Access-Control-Allow-Origin").Single());
        Assert.Contains("POST", permitido.Headers.GetValues("Access-Control-Allow-Methods").Single());
        Assert.False(rechazado.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Fact]
    public async Task Estado_informa_el_proveedor_del_chat()
    {
        var r = await Cliente().GetFromJsonAsync<JsonElement>("/api/estado");

        Assert.Equal("local", r.GetProperty("chat").GetProperty("proveedor").GetString());
    }

    private sealed class ModeloQueFalla(Exception e) : IModeloLenguaje
    {
        public string Proveedor => "local";
        public string Modelo => "falla";
        public Task<RespuestaModelo> GenerarAsync(string sistema, IReadOnlyList<MensajeChat> mensajes, int maxTokens, CancellationToken ct) =>
            throw e;
    }

    private static HttpRequestMessage Pedido(string url, string clave)
    {
        var m = new HttpRequestMessage(HttpMethod.Get, url);
        m.Headers.Add("X-Api-Key", clave);
        return m;
    }

    // ---------------------------------------------------------------- falsos

    private sealed class BuscadorFalso : IBuscador
    {
        public string? UltimaConsulta { get; private set; }
        public FiltrosBusqueda? UltimosFiltros { get; private set; }
        public int UltimoMaximo { get; private set; }
        public Exception? Falla { get; set; }

        public ResultadoBusqueda Resultado { get; set; } = new(
            [new ProyectoEncontrado(112, "Turismo rural en Ramona", ["LIC. EN COMUNICACION SOCIAL"], 2024, true, 0.03, 0.65f,
                [new FragmentoEncontrado(42, Guid.Empty, TipoChunk.Fragmento, "4.6 El Turismo Rural", 7, 8, "texto",
                    0.65f, "http://localhost/investigacion/pdf/x.pdf#page=7")])],
            false, 0.65f, [], TimeSpan.FromMilliseconds(130));

        public Task<ResultadoBusqueda> BuscarAsync(string consulta, FiltrosBusqueda? filtros, int maxProyectos, CancellationToken ct)
        {
            if (Falla is not null) throw Falla;
            (UltimaConsulta, UltimosFiltros, UltimoMaximo) = (consulta, filtros, maxProyectos);
            return Task.FromResult(Resultado);
        }

        public Task<ResultadoBusqueda> RelacionadosAsync(int idInv, int maxProyectos, CancellationToken ct) =>
            idInv == 999 ? throw new ProyectoNoEncontradoException(idInv) : Task.FromResult(Resultado);
    }

    private sealed class ConsultasFalsas : IConsultasIndice
    {
        public int UltimasPaginasAlrededor { get; private set; } = -1;

        public Task<DetalleProyecto?> ProyectoAsync(int idInv, CancellationToken ct) =>
            Task.FromResult(idInv != 112 ? null : new DetalleProyecto(112, "Turismo rural", "PIIN", ["COMUNICACION"], null, [], [],
                null, null, 2024, null, "Finalizado, con informe final.",
                [new InformeProyecto(Guid.Empty, 363, "x.pdf", null, 74, 70, "http://localhost/investigacion/pdf/x.pdf",
                    [new SeccionInforme("2 EL PROBLEMA", 5, "http://localhost/investigacion/pdf/x.pdf#page=5")])]));

        public Task<ContextoFragmento?> ContextoAsync(long chunkId, int paginasAlrededor, CancellationToken ct)
        {
            UltimasPaginasAlrededor = paginasAlrededor;
            return Task.FromResult(chunkId != 42 ? null : new ContextoFragmento(42, TipoChunk.Fragmento, 112, "Turismo rural",
                Guid.Empty, "4.6", 7, 7, "texto", [new PaginaTexto(6, "a", "u#page=6"), new PaginaTexto(7, "b", "u#page=7")], "u#page=7"));
        }

        public Task<PaginasDocumento?> PaginasAsync(Guid documentoId, int desde, int hasta, CancellationToken ct) =>
            Task.FromResult<PaginasDocumento?>(null);

        public Task<ValoresFiltros> FiltrosAsync(CancellationToken ct) =>
            Task.FromResult(new ValoresFiltros(["ABOGACIA"], ["PIIN"], 2003, 2026, 135, 73));

        public Task<EstadoServicio> EstadoAsync(CancellationToken ct) =>
            Task.FromResult(new EstadoServicio(73, 5227, 135, 135, "BAAI/bge-m3", null));
    }
}
