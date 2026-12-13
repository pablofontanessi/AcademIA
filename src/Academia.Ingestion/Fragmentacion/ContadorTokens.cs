using Microsoft.ML.Tokenizers;

namespace Academia.Ingestion.Fragmentacion;

/// <summary>Cuenta tokens como los cuenta el modelo de embeddings.</summary>
public interface IContadorTokens
{
    int Contar(string texto);
}

/// <summary>
/// Tokenizador real de BGE-M3 (SentencePiece de XLM-RoBERTa, archivo <c>sentencepiece.bpe.model</c> del repositorio
/// BAAI/bge-m3). Asi el tamano de los fragmentos es exacto y ninguno supera lo que procesa el modelo.
/// </summary>
public sealed class ContadorTokensBgeM3 : IContadorTokens
{
    public const string ArchivoModelo = "sentencepiece.bpe.model";

    private readonly Tokenizer _tokenizer;

    public ContadorTokensBgeM3(string rutaModelo)
    {
        if (!File.Exists(rutaModelo))
            throw new FileNotFoundException(
                $"No se encontro el tokenizador de BGE-M3 en '{rutaModelo}'. Descargarlo con " +
                "herramientas\\entorno-dev\\descargar-modelo.ps1 o configurar Modelo:Carpeta.", rutaModelo);
        using var stream = File.OpenRead(rutaModelo);
        _tokenizer = SentencePieceTokenizer.Create(stream, false, false);
    }

    public int Contar(string texto) => string.IsNullOrEmpty(texto) ? 0 : _tokenizer.CountTokens(texto);

    // Tokens especiales de XLM-RoBERTa (esquema de fairseq), como los usa el modelo.
    public const int IdInicio = 0;   // <s>
    public const int IdRelleno = 1;  // <pad>
    public const int IdFin = 2;      // </s>
    public const int IdDesconocido = 3; // <unk>

    /// <summary>
    /// Ids que recibe el modelo: &lt;s&gt; texto &lt;/s&gt;, truncado a <paramref name="maxTokens"/>.
    /// El archivo de SentencePiece numera distinto que el modelo: el modelo usa id + 1 (los 4 primeros son
    /// especiales), y el desconocido de SentencePiece (0) pasa a &lt;unk&gt; (3). Igual que XLMRobertaTokenizer.
    /// </summary>
    public long[] IdsModelo(string texto, int maxTokens)
    {
        var ids = _tokenizer.EncodeToIds(texto);
        var largo = Math.Min(ids.Count, maxTokens - 2);
        var resultado = new long[largo + 2];
        resultado[0] = IdInicio;
        for (var i = 0; i < largo; i++)
            resultado[i + 1] = ids[i] == 0 ? IdDesconocido : ids[i] + 1;
        resultado[^1] = IdFin;
        return resultado;
    }
}

/// <summary>
/// Aproximacion sin archivos (para pruebas): en espanol, el tokenizador de XLM-R produce ~1,4 tokens por palabra.
/// </summary>
public sealed class ContadorTokensAproximado : IContadorTokens
{
    public int Contar(string texto)
    {
        if (string.IsNullOrWhiteSpace(texto)) return 0;
        var palabras = texto.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        return (int)Math.Ceiling(palabras * 1.4);
    }
}
