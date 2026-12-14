using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Academia.Chat;
using Academia.Domain;
using Academia.Infrastructure.Busqueda;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Academia.Tests;

/// <summary>Fase 3: el asistente (busqueda + modelo) con buscador y modelo falsos.</summary>
public class AsistenteTests
{
    private readonly BuscadorFalso _buscador = new();
    private readonly ConsultasFalsas _consultas = new();
    private readonly ModeloFalso _modelo = new();

    private AsistenteInvestigaciones Asistente(int maxFragmentos = 5) =>
        new(_buscador, _consultas, _modelo, Options.Create(new OpcionesChat { MaxFragmentos = maxFragmentos }),
            NullLogger<AsistenteInvestigaciones>.Instance);

    private static ProyectoEncontrado Proyecto(int id, string titulo, params (long Chunk, int Pagina)[] fragmentos) =>
        new(id, titulo, ["LIC. EN TURISMO"], 2024, true, 0.03, 0.7f,
            fragmentos.Select(f => new FragmentoEncontrado(f.Chunk, Guid.Empty, TipoChunk.Fragmento, "Marco teórico", f.Pagina, f.Pagina,
                $"texto del fragmento {f.Chunk}", 0.7f, $"http://x/pdf/{id}.pdf#page={f.Pagina}")).ToList());

    [Fact]
    public async Task Sin_evidencia_no_llama_al_modelo()
    {
        _buscador.Resultado = new ResultadoBusqueda([], true, 0.4f, [], TimeSpan.Zero);

        var r = await Asistente().PreguntarAsync("receta de alfajores", null, null, CancellationToken.None);

        Assert.True(r.SinEvidencia);
        Assert.Equal(Indicaciones.SinEvidencia, r.Respuesta);
        Assert.Empty(r.Fuentes);
        Assert.Equal(0, _modelo.Llamadas);
    }

    [Fact]
    public async Task Pasa_fuentes_numeradas_de_varios_proyectos_y_marca_las_citadas()
    {
        _buscador.Resultado = new ResultadoBusqueda(
            [Proyecto(112, "Turismo rural en Ramona", (1, 13), (2, 15)), Proyecto(79, "Narrativa transmedia", (3, 10))],
            false, 0.7f, [], TimeSpan.Zero);
        _modelo.Respuesta = "Sí: hay un proyecto sobre turismo rural [1] y otro sobre narrativa [3][9].";

        var r = await Asistente(maxFragmentos: 3).PreguntarAsync("¿Hay investigaciones sobre turismo rural?", null, null, CancellationToken.None);

        // Se eligen el mejor de cada proyecto y despues los segundos (1, 3, 2), pero se numeran agrupados por proyecto.
        Assert.Equal([1L, 2, 3], r.Fuentes.Select(f => f.ChunkId));
        Assert.Equal([1, 2, 3], r.Fuentes.Select(f => f.Numero));
        var enviado = _modelo.UltimosMensajes!.Single().Texto.Replace("\r\n", "\n");
        Assert.Contains("Proyecto: Turismo rural en Ramona (2024, LIC. EN TURISMO; con informe final)\n[1] Sección: Marco teórico (página 13)", enviado);
        Assert.Contains("[2] Sección: Marco teórico (página 15)", enviado);
        Assert.Contains("Proyecto: Narrativa transmedia (2024, LIC. EN TURISMO; con informe final)\n[3] Sección", enviado);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(enviado, "Proyecto: Turismo rural en Ramona"));
        Assert.EndsWith("Pregunta: ¿Hay investigaciones sobre turismo rural?", enviado);
        // [9] no existe: se quita. Quedan citadas la 1 y la 3.
        Assert.Equal("Sí: hay un proyecto sobre turismo rural [1] y otro sobre narrativa [3].", r.Respuesta);
        Assert.Equal([true, false, true], r.Fuentes.Select(f => f.Citada));
        Assert.Equal(Indicaciones.Pregunta, _modelo.UltimoSistema);
    }

    [Fact]
    public async Task En_un_seguimiento_suma_la_pregunta_anterior_y_manda_el_historial_sin_citas()
    {
        _buscador.Resultado = new ResultadoBusqueda([Proyecto(112, "Turismo rural", (1, 13))], false, 0.7f, [], TimeSpan.Zero);
        MensajeChat[] historial =
        [
            new(MensajeChat.Usuario, "¿Hay investigaciones sobre turismo rural?"),
            new(MensajeChat.Asistente, "Sí, sobre Ramona [1][2]."),
        ];

        var r = await Asistente().PreguntarAsync("¿Y qué metodología usó ese proyecto?", historial, null, CancellationToken.None);

        Assert.Equal("¿Hay investigaciones sobre turismo rural? ¿Y qué metodología usó ese proyecto?", r.ConsultaBusqueda);
        Assert.Equal(3, _modelo.UltimosMensajes!.Count);
        Assert.Equal("Sí, sobre Ramona .", _modelo.UltimosMensajes[1].Texto.Trim().Replace("  ", " "));
    }

    [Theory]
    [InlineData("¿Existe alguna investigación sobre violencia de género en adolescentes?", false)]
    [InlineData("¿quién la dirige?", true)]
    [InlineData("y en Psicología", true)]
    [InlineData("¿Qué conclusiones tuvo ese estudio sobre la ciudad?", true)]
    public void Detecta_las_preguntas_de_seguimiento(string pregunta, bool suma)
    {
        var consulta = AsistenteInvestigaciones.ConsultaDeBusqueda(pregunta, [new(MensajeChat.Usuario, "turismo rural")]);

        Assert.Equal(suma ? $"turismo rural {pregunta}" : pregunta, consulta);
    }

    [Fact]
    public async Task Si_el_modelo_rechaza_responde_un_mensaje_neutro()
    {
        _buscador.Resultado = new ResultadoBusqueda([Proyecto(112, "Turismo rural", (1, 13))], false, 0.7f, [], TimeSpan.Zero);
        _modelo.Rechazar = true;

        var r = await Asistente().PreguntarAsync("pregunta", null, null, CancellationToken.None);

        Assert.StartsWith("No pude generar una respuesta", r.Respuesta);
        Assert.All(r.Fuentes, f => Assert.False(f.Citada));
    }

    [Fact]
    public void Para_resumir_elige_una_pagina_por_parte_del_informe()
    {
        var informe = new InformeProyecto(Guid.Empty, 1, "x.pdf", null, 60, 50, "u",
        [
            new SeccionInforme("RESUMEN", 2, "u"),
            new SeccionInforme("1. INTRODUCCIÓN", 4, "u"),
            new SeccionInforme("2. OBJETIVOS > 2.1 Objetivo general", 6, "u"),
            new SeccionInforme("3. METODOLOGÍA", 9, "u"),
            new SeccionInforme("5. CONCLUSIONES", 40, "u"),
        ]);

        var paginas = AsistenteInvestigaciones.ElegirPaginas(informe);

        Assert.Equal([(2, "Resumen"), (6, "Objetivos"), (9, "Metodología"), (40, "Conclusiones")], paginas);
    }

    [Fact]
    public async Task Resume_con_las_paginas_elegidas()
    {
        var r = await Asistente().ResumirAsync(112, CancellationToken.None);

        Assert.NotNull(r);
        Assert.Equal("informe final", r.BasadoEn);
        Assert.Equal([2, 9], r.Paginas.Select(p => p.Numero));
        Assert.Contains("=== Resumen (página 2) ===", _modelo.UltimosMensajes!.Single().Texto);
        Assert.Equal(Indicaciones.Resumen, _modelo.UltimoSistema);
    }

    [Fact]
    public async Task Sin_informe_ni_resumen_no_llama_al_modelo()
    {
        var r = await Asistente().ResumirAsync(5, CancellationToken.None);

        Assert.Contains("no tiene informe final ni resumen", r!.Resumen);
        Assert.Equal(0, _modelo.Llamadas);
        Assert.Null(await Asistente().ResumirAsync(999, CancellationToken.None));
    }

    // ---------------------------------------------------------------- falsos

    internal sealed class ModeloFalso : IModeloLenguaje
    {
        public string Respuesta { get; set; } = "respuesta [1]";
        public bool Rechazar { get; set; }
        public int Llamadas { get; private set; }
        public string? UltimoSistema { get; private set; }
        public IReadOnlyList<MensajeChat>? UltimosMensajes { get; private set; }
        public string Proveedor => "local";
        public string Modelo => "falso";

        public Task<RespuestaModelo> GenerarAsync(string sistema, IReadOnlyList<MensajeChat> mensajes, int maxTokens, CancellationToken ct)
        {
            Llamadas++;
            (UltimoSistema, UltimosMensajes) = (sistema, mensajes);
            return Task.FromResult(new RespuestaModelo(Rechazar ? "" : Respuesta, 1000, 100, Rechazar));
        }
    }

    private sealed class BuscadorFalso : IBuscador
    {
        public ResultadoBusqueda Resultado { get; set; } = new([], true, 0, [], TimeSpan.Zero);

        public Task<ResultadoBusqueda> BuscarAsync(string consulta, FiltrosBusqueda? filtros, int maxProyectos, CancellationToken ct) =>
            Task.FromResult(Resultado);

        public Task<ResultadoBusqueda> RelacionadosAsync(int idInv, int maxProyectos, CancellationToken ct) => Task.FromResult(Resultado);
    }

    private sealed class ConsultasFalsas : IConsultasIndice
    {
        private static readonly Guid Doc = Guid.Parse("7d0b3f7e-0000-0000-0000-000000000001");

        public Task<DetalleProyecto?> ProyectoAsync(int idInv, CancellationToken ct) => Task.FromResult(idInv switch
        {
            112 => new DetalleProyecto(112, "Turismo rural", null, [], null, [], [], null, null, 2024, "resumen", "Finalizado, con informe final.",
                [new InformeProyecto(Doc, 363, "x.pdf", null, 60, 50, "u",
                    [new SeccionInforme("RESUMEN", 2, "u"), new SeccionInforme("METODOLOGÍA", 9, "u")])]),
            5 => new DetalleProyecto(5, "Sin nada", null, [], null, [], [], null, null, 2010, null, "Sin informe final cargado.", []),
            _ => null
        });

        public Task<PaginasDocumento?> PaginasAsync(Guid documentoId, int desde, int hasta, CancellationToken ct) =>
            Task.FromResult<PaginasDocumento?>(new PaginasDocumento(documentoId, 112, "Turismo rural", 60,
                [new PaginaTexto(desde, $"texto de la página {desde}", $"u#page={desde}")], "u"));

        public Task<ContextoFragmento?> ContextoAsync(long chunkId, int paginasAlrededor, CancellationToken ct) =>
            Task.FromResult<ContextoFragmento?>(null);

        public Task<ValoresFiltros> FiltrosAsync(CancellationToken ct) => throw new NotSupportedException();
        public Task<EstadoServicio> EstadoAsync(CancellationToken ct) => throw new NotSupportedException();
    }
}

/// <summary>Fase 3: el cliente del modelo local (API compatible con OpenAI) contra un servidor simulado.</summary>
public class ModeloLocalTests
{
    private sealed class ServidorFalso(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public string? UltimoCuerpo { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage pedido, CancellationToken ct)
        {
            UltimoCuerpo = pedido.Content is null ? null : await pedido.Content.ReadAsStringAsync(ct);
            return responder(pedido);
        }
    }

    private static ModeloLocal Modelo(HttpMessageHandler servidor) =>
        new(new HttpClient(servidor), Options.Create(new OpcionesChat()));

    [Fact]
    public async Task Manda_el_pedido_en_formato_openai_sin_modo_pensar()
    {
        var servidor = new ServidorFalso(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""
                {"choices":[{"message":{"role":"assistant","content":"<think>\n\n</think>\n\nHay un proyecto [1]."}}],
                 "usage":{"prompt_tokens":1200,"completion_tokens":40}}
                """, Encoding.UTF8, "application/json")
        });

        var r = await Modelo(servidor).GenerarAsync("sistema", [new(MensajeChat.Usuario, "hola")], 300, CancellationToken.None);

        Assert.Equal("Hay un proyecto [1].", r.Texto);
        Assert.Equal((1200, 40), (r.TokensEntrada, r.TokensSalida));
        var cuerpo = JsonNode.Parse(servidor.UltimoCuerpo!)!;
        Assert.Equal("system", cuerpo["messages"]![0]!["role"]!.GetValue<string>());
        Assert.Equal("user", cuerpo["messages"]![1]!["role"]!.GetValue<string>());
        Assert.Equal(300, cuerpo["max_tokens"]!.GetValue<int>());
        Assert.False(cuerpo["chat_template_kwargs"]!["enable_thinking"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Si_el_servidor_no_esta_da_un_error_claro()
    {
        var servidor = new ServidorFalso(_ => throw new HttpRequestException("No connection could be made"));

        var e = await Assert.ThrowsAsync<ModeloNoDisponibleException>(() =>
            Modelo(servidor).GenerarAsync("s", [new(MensajeChat.Usuario, "x")], 10, CancellationToken.None));

        Assert.Contains("iniciar-modelo-local.ps1", e.Message);
    }

    [Fact]
    public async Task Un_error_del_servidor_se_informa()
    {
        var servidor = new ServidorFalso(_ => new HttpResponseMessage(HttpStatusCode.BadRequest)
        {
            Content = new StringContent("""{"error":{"message":"the request exceeds the available context size"}}""")
        });

        var e = await Assert.ThrowsAsync<ModeloNoDisponibleException>(() =>
            Modelo(servidor).GenerarAsync("s", [new(MensajeChat.Usuario, "x")], 10, CancellationToken.None));

        Assert.Contains("400", e.Message);
        Assert.Contains("context size", e.Message);
    }
}
