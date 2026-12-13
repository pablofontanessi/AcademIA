using System.Security.Cryptography;
using System.Text;

namespace Academia.Ingestion.Embeddings;

/// <summary>
/// Vectores ya calculados, en un archivo binario, indexados por el SHA-256 del modelo + texto. Evita recalcular los
/// ~5.000 fragmentos (la parte mas lenta de la ingesta) al repetir pruebas o al reindexar sin cambios de texto.
/// Si cambia el texto o el modelo, cambia la clave y el vector se vuelve a calcular.
/// </summary>
public sealed class CacheEmbeddings
{
    private const int Version = 1;
    private readonly string _ruta;
    private readonly Dictionary<string, float[]> _vectores = new(StringComparer.Ordinal);
    private bool _cambios;

    public CacheEmbeddings(string ruta)
    {
        _ruta = ruta;
        if (File.Exists(ruta)) Cargar();
    }

    public int Cantidad => _vectores.Count;

    public static string Clave(string modelo, string texto) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(modelo + "\n" + texto)));

    public bool Intentar(string clave, out float[] vector) => _vectores.TryGetValue(clave, out vector!);

    public void Agregar(string clave, float[] vector)
    {
        _vectores[clave] = vector;
        _cambios = true;
    }

    /// <summary>
    /// Devuelve los vectores de todos los textos: los que estan en el cache y los demas calculados con el generador
    /// (que se agregan al cache). <paramref name="progreso"/> recibe (calculados, a calcular).
    /// </summary>
    public float[][] Obtener(IGeneradorEmbeddings generador, IReadOnlyList<string> textos, CancellationToken ct,
        Action<int, int>? progreso = null)
    {
        var claves = textos.Select(t => Clave(generador.Modelo, t)).ToArray();
        var resultado = new float[textos.Count][];
        var faltan = new List<int>();
        for (var i = 0; i < textos.Count; i++)
        {
            if (Intentar(claves[i], out var v)) resultado[i] = v;
            else faltan.Add(i);
        }
        if (faltan.Count == 0) return resultado;

        // De a bloques, guardando el cache entre bloques: si se corta, no se pierde lo calculado.
        const int bloque = 64;
        var hechos = 0;
        foreach (var parte in faltan.Chunk(bloque))
        {
            var vectores = generador.Generar(parte.Select(i => textos[i]).ToList(), ct);
            for (var k = 0; k < parte.Length; k++)
            {
                resultado[parte[k]] = vectores[k];
                Agregar(claves[parte[k]], vectores[k]);
            }
            hechos += parte.Length;
            Guardar();
            progreso?.Invoke(hechos, faltan.Count);
        }
        return resultado;
    }

    public void Guardar()
    {
        if (!_cambios) return;
        Directory.CreateDirectory(Path.GetDirectoryName(_ruta)!);
        var temporal = _ruta + ".tmp";
        using (var fs = new FileStream(temporal, FileMode.Create, FileAccess.Write))
        using (var w = new BinaryWriter(fs))
        {
            w.Write(Version);
            w.Write(_vectores.Count);
            foreach (var (clave, vector) in _vectores)
            {
                w.Write(clave);
                w.Write(vector.Length);
                foreach (var x in vector) w.Write(x);
            }
        }
        File.Move(temporal, _ruta, overwrite: true);
        _cambios = false;
    }

    private void Cargar()
    {
        using var fs = File.OpenRead(_ruta);
        using var r = new BinaryReader(fs);
        if (r.ReadInt32() != Version) return; // formato viejo: se recalcula
        var cantidad = r.ReadInt32();
        for (var i = 0; i < cantidad; i++)
        {
            var clave = r.ReadString();
            var largo = r.ReadInt32();
            var v = new float[largo];
            for (var j = 0; j < largo; j++) v[j] = r.ReadSingle();
            _vectores[clave] = v;
        }
    }
}
