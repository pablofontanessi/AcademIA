using Academia.Ingestion.Embeddings;

namespace Academia.Tests;

public class CacheEmbeddingsTests : IDisposable
{
    private readonly string _carpeta = Path.Combine(Path.GetTempPath(), "academia-tests", Guid.NewGuid().ToString("N"));
    private string Ruta => Path.Combine(_carpeta, "cache.bin");

    public void Dispose()
    {
        if (Directory.Exists(_carpeta)) Directory.Delete(_carpeta, true);
    }

    /// <summary>Generador falso: el vector es [largo del texto, 1, 0], y cuenta cuantos textos calculo.</summary>
    private sealed class GeneradorFalso(string modelo = "falso") : IGeneradorEmbeddings
    {
        public int Calculados { get; private set; }
        public string Modelo => modelo;
        public int Dimension => 3;

        public float[][] Generar(IReadOnlyList<string> textos, CancellationToken ct = default, Action<int>? progreso = null)
        {
            Calculados += textos.Count;
            return textos.Select(t => new float[] { t.Length, 1, 0 }).ToArray();
        }
    }

    [Fact]
    public void Calcula_solo_los_textos_que_no_estan_y_los_persiste()
    {
        var generador = new GeneradorFalso();
        var cache = new CacheEmbeddings(Ruta);

        var primera = cache.Obtener(generador, ["uno", "dos", "tres"], CancellationToken.None);
        var segunda = new CacheEmbeddings(Ruta).Obtener(generador, ["tres", "cuatro", "uno"], CancellationToken.None);

        Assert.Equal(4, generador.Calculados); // "tres" y "uno" salieron del archivo
        Assert.Equal([3f, 1, 0], primera[0]);
        Assert.Equal([4f, 1, 0], segunda[0]);
        Assert.Equal([6f, 1, 0], segunda[1]);
        Assert.Equal(primera[0], segunda[2]);
    }

    [Fact]
    public void Otro_modelo_no_usa_los_vectores_del_anterior()
    {
        new CacheEmbeddings(Ruta).Obtener(new GeneradorFalso("modelo-a"), ["texto"], CancellationToken.None);
        var otro = new GeneradorFalso("modelo-b");

        new CacheEmbeddings(Ruta).Obtener(otro, ["texto"], CancellationToken.None);

        Assert.Equal(1, otro.Calculados);
    }

    [Fact]
    public void Informa_el_progreso_y_conserva_el_orden()
    {
        var textos = Enumerable.Range(1, 150).Select(i => new string('x', i)).ToList();
        var avances = new List<(int, int)>();

        var vectores = new CacheEmbeddings(Ruta).Obtener(new GeneradorFalso(), textos, CancellationToken.None,
            (hechos, total) => avances.Add((hechos, total)));

        Assert.Equal([(64, 150), (128, 150), (150, 150)], avances);
        Assert.All(Enumerable.Range(0, 150), i => Assert.Equal(i + 1, vectores[i][0]));
    }
}

public class SimilitudTests
{
    [Fact]
    public void Normaliza_y_calcula_el_coseno()
    {
        float[] a = [3, 4];
        float[] b = [4, 3];
        GeneradorEmbeddingsBgeM3.Normalizar(a);
        GeneradorEmbeddingsBgeM3.Normalizar(b);

        Assert.Equal(0.6f, a[0], 5);
        Assert.Equal(24f / 25f, GeneradorEmbeddingsBgeM3.Similitud(a, b), 5);
        Assert.Equal(1f, GeneradorEmbeddingsBgeM3.Similitud(a, a), 5);
    }
}
