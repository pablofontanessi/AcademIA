using Academia.Ingestion.Fragmentacion;
using Microsoft.ML.OnnxRuntime;

namespace Academia.Ingestion.Embeddings;

/// <summary>Convierte textos en vectores normalizados (longitud 1): la similitud coseno es el producto punto.</summary>
public interface IGeneradorEmbeddings
{
    /// <summary>Nombre del modelo, para documentos.modelo_embedding.</summary>
    string Modelo { get; }

    int Dimension { get; }

    /// <summary>Un vector por texto, en el mismo orden. <paramref name="progreso"/> recibe la cantidad ya procesada.</summary>
    float[][] Generar(IReadOnlyList<string> textos, CancellationToken ct = default, Action<int>? progreso = null);
}

/// <summary>
/// BGE-M3 (BAAI, MIT) en ONNX Runtime sobre CPU. Vector denso: el estado oculto del primer token (&lt;s&gt;,
/// "CLS pooling"), normalizado. Es como lo calcula el modelo original para la busqueda densa.
/// Los textos se ordenan por largo y se procesan en lotes con relleno, para no gastar calculo en el relleno.
/// </summary>
public sealed class GeneradorEmbeddingsBgeM3 : IGeneradorEmbeddings, IDisposable
{
    private readonly ContadorTokensBgeM3 _tokenizador;
    private readonly OpcionesModelo _opciones;
    private readonly InferenceSession _sesion;
    private readonly string _salida;
    private readonly bool _usaTokenTypeIds;

    public GeneradorEmbeddingsBgeM3(ContadorTokensBgeM3 tokenizador, OpcionesModelo opciones)
    {
        if (!File.Exists(opciones.RutaOnnx))
            throw new FileNotFoundException(
                $"No se encontro el modelo ONNX en '{opciones.RutaOnnx}'. Descargarlo con " +
                "herramientas\\entorno-dev\\descargar-modelo.ps1 o configurar Modelo:Carpeta.", opciones.RutaOnnx);
        _tokenizador = tokenizador;
        _opciones = opciones;

        var so = new SessionOptions
        {
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
            ExecutionMode = ExecutionMode.ORT_SEQUENTIAL,
        };
        if (opciones.Hilos > 0) so.IntraOpNumThreads = opciones.Hilos;
        _sesion = new InferenceSession(opciones.RutaOnnx, so);

        _usaTokenTypeIds = _sesion.InputMetadata.ContainsKey("token_type_ids");
        // El export de BAAI devuelve last_hidden_state [lote, tokens, 1024]; si viniera ya agrupado, se usa tal cual.
        _salida = _sesion.OutputMetadata.ContainsKey("last_hidden_state")
            ? "last_hidden_state"
            : _sesion.OutputMetadata.Keys.First();
        Dimension = _sesion.OutputMetadata[_salida].Dimensions[^1];
        if (Dimension <= 0) Dimension = Academia.Domain.Chunk.DimensionEmbedding;
    }

    public string Modelo => _opciones.Nombre;
    public int Dimension { get; }

    /// <summary>Entradas y salidas del grafo, para diagnostico.</summary>
    public string DescribirModelo() =>
        "Entradas: " + string.Join(", ", _sesion.InputMetadata.Select(m => $"{m.Key} [{string.Join(",", m.Value.Dimensions)}]")) +
        " | Salidas: " + string.Join(", ", _sesion.OutputMetadata.Select(m => $"{m.Key} [{string.Join(",", m.Value.Dimensions)}]")) +
        $" | Se usa: {_salida}";

    public float[][] Generar(IReadOnlyList<string> textos, CancellationToken ct = default, Action<int>? progreso = null)
    {
        var ids = textos.Select(t => _tokenizador.IdsModelo(t, _opciones.MaxTokens)).ToArray();
        var orden = Enumerable.Range(0, ids.Length).OrderBy(i => ids[i].Length).ToArray();
        var resultado = new float[textos.Count][];
        var hechos = 0;

        var inicio = 0;
        while (inicio < orden.Length)
        {
            ct.ThrowIfCancellationRequested();
            // Lote: hasta TamanoLote textos, sin pasar TokensPorLote (cantidad x largo del mas largo, que es el ultimo).
            var fin = inicio + 1;
            while (fin < orden.Length && fin - inicio < _opciones.TamanoLote
                   && (fin - inicio + 1) * ids[orden[fin]].Length <= _opciones.TokensPorLote)
                fin++;

            var lote = orden[inicio..fin];
            var vectores = Ejecutar(lote.Select(i => ids[i]).ToArray());
            for (var k = 0; k < lote.Length; k++) resultado[lote[k]] = vectores[k];

            hechos += lote.Length;
            progreso?.Invoke(hechos);
            inicio = fin;
        }
        return resultado;
    }

    private float[][] Ejecutar(long[][] lote)
    {
        var filas = lote.Length;
        var largo = lote.Max(x => x.Length);
        var entrada = new long[filas * largo];
        var mascara = new long[filas * largo];
        for (var f = 0; f < filas; f++)
        {
            var ids = lote[f];
            for (var t = 0; t < largo; t++)
            {
                var esToken = t < ids.Length;
                entrada[f * largo + t] = esToken ? ids[t] : ContadorTokensBgeM3.IdRelleno;
                mascara[f * largo + t] = esToken ? 1 : 0;
            }
        }

        long[] forma = [filas, largo];
        using var ortIds = OrtValue.CreateTensorValueFromMemory(entrada, forma);
        using var ortMascara = OrtValue.CreateTensorValueFromMemory(mascara, forma);
        using var ortTipos = _usaTokenTypeIds ? OrtValue.CreateTensorValueFromMemory(new long[filas * largo], forma) : null;
        var entradas = new Dictionary<string, OrtValue> { ["input_ids"] = ortIds, ["attention_mask"] = ortMascara };
        if (ortTipos is not null) entradas["token_type_ids"] = ortTipos;

        using var opcionesRun = new RunOptions();
        using var salidas = _sesion.Run(opcionesRun, entradas, [_salida]);
        var tensor = salidas[0];
        var dims = tensor.GetTensorTypeAndShape().Shape;
        var datos = tensor.GetTensorDataAsSpan<float>();

        var dim = (int)dims[^1];
        var paso = dims.Length == 3 ? (int)(dims[1] * dim) : dim; // [lote, tokens, dim] -> primer token de cada fila
        var vectores = new float[filas][];
        for (var f = 0; f < filas; f++)
        {
            var v = datos.Slice(f * paso, dim).ToArray();
            Normalizar(v);
            vectores[f] = v;
        }
        return vectores;
    }

    public static void Normalizar(float[] v)
    {
        double suma = 0;
        foreach (var x in v) suma += x * x;
        var norma = (float)Math.Sqrt(suma);
        if (norma == 0) return;
        for (var i = 0; i < v.Length; i++) v[i] /= norma;
    }

    /// <summary>Similitud coseno de dos vectores normalizados.</summary>
    public static float Similitud(float[] a, float[] b)
    {
        float s = 0;
        for (var i = 0; i < a.Length; i++) s += a[i] * b[i];
        return s;
    }

    public void Dispose() => _sesion.Dispose();
}
