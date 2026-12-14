using Academia.Domain;
using Academia.Ingestion;
using Academia.Ingestion.Embeddings;
using Academia.Ingestion.Extraccion;
using Academia.Ingestion.Fragmentacion;
using Academia.Ingestion.Indexacion;
using Academia.Tests.Soporte;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Academia.Tests;

/// <summary>Paso 5: la corrida completa (sincronizacion + indexacion) con extractor y modelo falsos.</summary>
public class IndexacionTests : IDisposable
{
    private const string Modelo = "modelo-falso";
    private readonly Escenario _e = new();
    private readonly ExtractorFalso _extractor = new();
    private readonly GeneradorFalso _generador = new();
    private int _cargasModelo;

    public IndexacionTests() => _e.Indexador = Indexador();

    public void Dispose() => _e.Dispose();

    private Indexador Indexador(int maxDocumentos = 0, Func<IGeneradorEmbeddings>? generador = null)
    {
        var tokens = new ContadorTokensAproximado();
        var opciones = _e.Opciones;
        opciones.MaxDocumentosPorCorrida = maxDocumentos;
        return new Indexador(_e.Repo, _extractor,
            () => tokens,
            () => new Fragmentador(tokens, new OpcionesFragmentacion()),
            generador ?? (() => { _cargasModelo++; return _generador; }),
            () => new CacheEmbeddings(opciones.RutaCacheEmbeddings),
            Options.Create(new OpcionesModelo { Nombre = Modelo }),
            Options.Create(opciones),
            _e.Reloj,
            NullLogger<Indexador>.Instance);
    }

    private static string Informe(string tema) =>
        string.Join("\n", Enumerable.Range(1, 3).Select(p =>
            string.Concat(Enumerable.Repeat($"El proyecto estudia {tema} en la región con entrevistas y encuestas a productores locales. ", 25))));

    private Documento Doc(int idAct) => _e.Repo.Documentos[idAct];

    [Fact]
    public async Task Indexa_el_documento_nuevo_y_arma_las_fichas()
    {
        _e.Actividad(1, _e.EscribirPdf("final.pdf", Informe("el turismo rural")));

        var r = await _e.CorrerAsync();

        Assert.Equal(CodigoSalida.Ok, r.Codigo);
        var doc = Doc(1);
        Assert.Equal(EstadoDocumento.Indexado, doc.Estado);
        Assert.Equal(Modelo, doc.ModeloEmbedding);
        Assert.Equal(3, doc.TotalPaginas);
        Assert.NotNull(doc.FechaIndexacion);

        var chunks = _e.Repo.Chunks[doc.DocumentoId];
        Assert.Equal(doc.TotalChunks, chunks.Count);
        Assert.All(chunks, c =>
        {
            Assert.Equal(TipoChunk.Fragmento, c.Tipo);
            Assert.Equal(10, c.IdInv);
            Assert.NotNull(c.Embedding);
            Assert.InRange(c.PaginaInicio!.Value, 1, 3);
            Assert.Contains("Proyecto diez", c.Contexto);
        });
        Assert.Equal([1, 2, 3], _e.Repo.Paginas[doc.DocumentoId].Select(p => p.NumeroPagina));

        // Una ficha por proyecto, con su estado.
        Assert.Equal([10, 20], _e.Repo.Fichas.Keys.Order());
        Assert.Contains("Finalizado", _e.Repo.Fichas[10].Texto);
        Assert.Contains("Sin informe final", _e.Repo.Fichas[20].Texto);
        Assert.All(_e.Repo.Fichas.Values, f => Assert.Null(f.DocumentoId));

        Assert.Equal(1, r.Corrida!.Indexados);
        Assert.Equal(2, r.Corrida.Fichas);
        Assert.Contains(r.Corrida.Detalles, d => d.Resultado == ResultadoArchivo.Indexado && d.IdAct == 1);
    }

    [Fact]
    public async Task Sin_cambios_no_recalcula_ni_carga_el_modelo()
    {
        _e.Actividad(1, _e.EscribirPdf("final.pdf", Informe("el turismo rural")));
        await _e.CorrerAsync();
        var calculados = _generador.Calculados;
        var guardadosFichas = _e.Repo.GuardadosFichas;
        _cargasModelo = 0;

        _e.Indexador = Indexador();
        var r = await _e.CorrerAsync(ModoCorrida.Vigilancia);

        Assert.Equal(calculados, _generador.Calculados);
        Assert.Equal(0, _cargasModelo);
        Assert.Equal(guardadosFichas, _e.Repo.GuardadosFichas);
        Assert.Equal(1, _extractor.Lecturas);
        Assert.False(r.Corrida!.TieneNovedades);
    }

    [Fact]
    public async Task Reindexar_usa_el_cache_y_no_recalcula_los_vectores()
    {
        _e.Actividad(1, _e.EscribirPdf("final.pdf", Informe("el turismo rural")));
        await _e.CorrerAsync();
        var calculados = _generador.Calculados;
        _cargasModelo = 0;

        _e.Indexador = Indexador();
        var r = await _e.CorrerAsync(reindexar: true);

        Assert.Equal(1, r.Corrida!.Indexados);
        Assert.Equal(2, r.Corrida.Fichas);
        Assert.Equal(2, _extractor.Lecturas);
        Assert.Equal(calculados, _generador.Calculados); // mismos textos: salen del cache
        Assert.Equal(0, _cargasModelo);
    }

    [Fact]
    public async Task Pdf_sin_texto_queda_con_error_y_no_se_reintenta_hasta_que_cambie()
    {
        var ruta = _e.EscribirPdf("escaneado.pdf", ExtractorFalso.Escaneado);
        _e.Actividad(1, ruta);

        var r1 = await _e.CorrerAsync();

        var doc = Doc(1);
        Assert.Equal(EstadoDocumento.Error, doc.Estado);
        Assert.True(doc.ErrorIndexacion);
        Assert.Equal(DocumentoExtraido.MotivoSinTexto, doc.Motivo);
        Assert.NotNull(doc.RutaCopia);
        Assert.Equal(CodigoSalida.ConErrores, r1.Codigo);
        Assert.Contains("Finalizado", _e.Repo.Fichas[10].Texto); // tiene informe, aunque no se pueda leer

        var r2 = await _e.CorrerAsync(ModoCorrida.Vigilancia);
        Assert.Equal(1, _extractor.Lecturas);
        Assert.False(r2.Corrida!.TieneNovedades);
        Assert.Equal(CodigoSalida.Ok, r2.Codigo);

        // Suben una version con texto: se indexa.
        _e.EscribirPdf("escaneado.pdf", Informe("la lecheria"), TimeSpan.FromMinutes(30));
        var r3 = await _e.CorrerAsync();
        Assert.Equal(EstadoDocumento.Indexado, Doc(1).Estado);
        Assert.False(Doc(1).ErrorIndexacion);
        Assert.Equal(1, r3.Corrida!.Reactivados);
        Assert.Equal(1, r3.Corrida.Indexados);
    }

    [Fact]
    public async Task Pdf_que_no_se_puede_leer_queda_con_error_de_contenido()
    {
        _e.Actividad(1, _e.EscribirPdf("roto.pdf", ExtractorFalso.Roto));

        await _e.CorrerAsync();

        Assert.Equal(EstadoDocumento.Error, Doc(1).Estado);
        Assert.True(Doc(1).ErrorIndexacion);
        Assert.StartsWith("No se pudo leer el PDF", Doc(1).Motivo);
    }

    [Fact]
    public async Task Si_falla_la_base_el_documento_sigue_pendiente_y_se_reintenta()
    {
        _e.Actividad(1, _e.EscribirPdf("final.pdf", Informe("el turismo rural")));
        _e.Repo.FallaIndexacion = new InvalidOperationException("conexion perdida");

        var r1 = await _e.CorrerAsync();

        Assert.Equal(CodigoSalida.ConErrores, r1.Codigo);
        Assert.Equal(EstadoDocumento.Pendiente, Doc(1).Estado);
        Assert.False(Doc(1).ErrorIndexacion);
        Assert.Contains(r1.Corrida!.Detalles, d => d.Resultado == ResultadoArchivo.Error && d.Motivo!.Contains("conexion perdida"));

        _e.Repo.FallaIndexacion = null;
        _e.Indexador = Indexador();
        var r2 = await _e.CorrerAsync();

        Assert.Equal(CodigoSalida.Ok, r2.Codigo);
        Assert.Equal(EstadoDocumento.Indexado, Doc(1).Estado);
    }

    [Fact]
    public async Task Sin_modelo_igual_sincroniza_y_deja_todo_pendiente()
    {
        _e.Actividad(1, _e.EscribirPdf("final.pdf", Informe("el turismo rural")));
        _e.Indexador = Indexador(generador: () => throw new FileNotFoundException("No se encontro el modelo ONNX"));

        var r = await _e.CorrerAsync();

        Assert.Equal(CodigoSalida.ConErrores, r.Codigo);
        Assert.Equal(1, r.Corrida!.Nuevos);
        Assert.Equal(1, r.Corrida.Errores);
        Assert.Contains("modelo de embeddings", r.Corrida.Mensaje);
        Assert.Equal(EstadoDocumento.Pendiente, Doc(1).Estado);
        Assert.Empty(_e.Repo.Fichas);
    }

    [Fact]
    public async Task La_ficha_se_actualiza_cuando_llega_el_informe_final()
    {
        await _e.CorrerAsync();
        Assert.Contains("Sin informe final", _e.Repo.Fichas[10].Texto);

        _e.Actividad(1, _e.EscribirPdf("final.pdf", Informe("el turismo rural")));
        _e.Indexador = Indexador();
        var r = await _e.CorrerAsync();

        Assert.Contains("Finalizado", _e.Repo.Fichas[10].Texto);
        Assert.Equal(1, r.Corrida!.Fichas); // solo la del proyecto 10
    }

    [Fact]
    public async Task Borra_la_ficha_del_proyecto_que_ya_no_existe()
    {
        await _e.CorrerAsync();
        _e.Fuente.Proyectos.RemoveAll(p => p.IdInv == 20);

        _e.Indexador = Indexador();
        await _e.CorrerAsync();

        Assert.Equal([10], _e.Repo.Fichas.Keys);
    }

    [Fact]
    public async Task Respeta_el_maximo_de_documentos_por_corrida()
    {
        _e.Actividad(1, _e.EscribirPdf("a.pdf", Informe("el turismo rural")));
        _e.Actividad(2, _e.EscribirPdf("b.pdf", Informe("la lecheria")));
        _e.Indexador = Indexador(maxDocumentos: 1);

        await _e.CorrerAsync();
        Assert.Equal([EstadoDocumento.Indexado, EstadoDocumento.Pendiente], [Doc(1).Estado, Doc(2).Estado]);

        _e.Indexador = Indexador(maxDocumentos: 1);
        await _e.CorrerAsync();
        Assert.Equal(EstadoDocumento.Indexado, Doc(2).Estado);
    }

    [Fact]
    public void Si_cambia_el_modelo_se_vuelven_a_indexar()
    {
        var docs = new[]
        {
            new Documento { IdAct = 1, Estado = EstadoDocumento.Indexado, ModeloEmbedding = Modelo, RutaCopia = "a" },
            new Documento { IdAct = 2, Estado = EstadoDocumento.Indexado, ModeloEmbedding = "otro-modelo", RutaCopia = "b" },
            new Documento { IdAct = 3, Estado = EstadoDocumento.Pendiente, RutaCopia = "c" },
            new Documento { IdAct = 4, Estado = EstadoDocumento.Error, ErrorIndexacion = true, RutaCopia = "d" },
            new Documento { IdAct = 5, Estado = EstadoDocumento.Duplicado },
            // El proyecto cambio en MySQL despues de indexar el documento.
            new Documento
            {
                IdAct = 6, Estado = EstadoDocumento.Indexado, ModeloEmbedding = Modelo, RutaCopia = "f",
                FechaIndexacion = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc),
                Proyecto = new Proyecto { FechaSincronizacion = new DateTime(2026, 12, 2, 0, 0, 0, DateTimeKind.Utc) }
            },
            new Documento
            {
                IdAct = 7, Estado = EstadoDocumento.Indexado, ModeloEmbedding = Modelo, RutaCopia = "g",
                FechaIndexacion = new DateTime(2026, 12, 2, 0, 0, 0, DateTimeKind.Utc),
                Proyecto = new Proyecto { FechaSincronizacion = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc) }
            },
        };

        Assert.Equal([2, 3, 6], Indexador().Seleccionar(docs, reindexar: false).Select(d => d.IdAct));
        Assert.Equal([1, 2, 3, 4, 6, 7], Indexador().Seleccionar(docs, reindexar: true).Select(d => d.IdAct));
    }

    /// <summary>Lee la copia como texto: cada linea es una pagina. Dos contenidos especiales simulan un escaneado y un PDF roto.</summary>
    private sealed class ExtractorFalso : IExtractorTexto
    {
        public const string Escaneado = "ESCANEADO";
        public const string Roto = "ROTO";
        public int Lecturas { get; private set; }

        public DocumentoExtraido Extraer(string rutaPdf, CancellationToken ct = default)
        {
            Lecturas++;
            var contenido = File.ReadAllText(rutaPdf);
            if (contenido == Roto) throw new InvalidDataException("xref dañada");
            var paginas = contenido == Escaneado
                ? [new PaginaExtraida(1, []), new PaginaExtraida(2, [])]
                : contenido.Split('\n').Select((t, i) => new PaginaExtraida(i + 1, [new Bloque(TipoBloque.Texto, t)])).ToList();
            return new DocumentoExtraido(paginas, "es", 11, [], []);
        }
    }

    private sealed class GeneradorFalso : IGeneradorEmbeddings
    {
        public int Calculados { get; private set; }
        public string Modelo => IndexacionTests.Modelo;
        public int Dimension => 3;

        public float[][] Generar(IReadOnlyList<string> textos, CancellationToken ct = default, Action<int>? progreso = null)
        {
            Calculados += textos.Count;
            return textos.Select(t => new float[] { t.Length, 1, 0 }).ToArray();
        }
    }
}
