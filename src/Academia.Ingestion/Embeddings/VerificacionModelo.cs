using System.Diagnostics;
using Academia.Ingestion.Fragmentacion;
using Microsoft.Extensions.Logging;

namespace Academia.Ingestion.Embeddings;

/// <summary>
/// Comprueba que el modelo instalado calcula lo mismo que el original, y mide la velocidad en esta PC.
/// Sirve tambien para validar la instalacion en la PC de la demo.
/// </summary>
public sealed class VerificacionModelo(ContadorTokensBgeM3 tokenizador, GeneradorEmbeddingsBgeM3 generador, ILogger<VerificacionModelo> log)
{
    /// <summary>
    /// Ejemplo de la ficha oficial de BGE-M3 (huggingface.co/BAAI/bge-m3): similitudes publicadas
    /// [[0.6265, 0.3477], [0.3499, 0.678]]. El original corre en fp16; en fp32 la diferencia es de milesimas.
    /// </summary>
    private static readonly string[] Preguntas = ["What is BGE M3?", "Defination of BM25"];

    private static readonly string[] Pasajes =
    [
        "BGE M3 is an embedding model supporting dense retrieval, lexical matching and multi-vector interaction.",
        "BM25 is a bag-of-words retrieval function that ranks a set of documents based on the query terms appearing in each document",
    ];

    private static readonly float[,] SimilitudesReferencia = { { 0.6265f, 0.3477f }, { 0.3499f, 0.678f } };
    private const float Tolerancia = 0.01f;

    /// <summary>Ids de XLMRobertaTokenizer para "Hello world": &lt;s&gt; ▁Hello ▁world &lt;/s&gt;.</summary>
    private static readonly long[] IdsReferencia = [0, 35378, 8999, 2];

    public bool Ejecutar(CancellationToken ct)
    {
        var ok = true;
        log.LogInformation("Modelo: {Descripcion}", generador.DescribirModelo());

        // 1. Tokenizador: mismos ids que el tokenizador de referencia (incluye el corrimiento de fairseq).
        var ids = tokenizador.IdsModelo("Hello world", 8192);
        var idsOk = ids.SequenceEqual(IdsReferencia);
        ok &= idsOk;
        log.Log(idsOk ? LogLevel.Information : LogLevel.Error, "Tokenizador: [{Ids}] (esperado [{Esperado}]) -> {Resultado}",
            string.Join(", ", ids), string.Join(", ", IdsReferencia), idsOk ? "OK" : "ERROR");

        // 2. Vectores: mismas similitudes que la ficha oficial.
        var q = generador.Generar(Preguntas, ct);
        var p = generador.Generar(Pasajes, ct);
        for (var i = 0; i < 2; i++)
        for (var j = 0; j < 2; j++)
        {
            var s = GeneradorEmbeddingsBgeM3.Similitud(q[i], p[j]);
            var esperado = SimilitudesReferencia[i, j];
            var bien = Math.Abs(s - esperado) <= Tolerancia;
            ok &= bien;
            log.Log(bien ? LogLevel.Information : LogLevel.Error, "Similitud [{I},{J}] = {Valor:0.0000} (referencia {Esperado:0.0000}) -> {Resultado}",
                i, j, s, esperado, bien ? "OK" : "ERROR");
        }
        var norma = Math.Sqrt(q[0].Sum(x => (double)x * x));
        log.LogInformation("Dimension {Dimension}, norma {Norma:0.0000}", q[0].Length, norma);

        // 3. Velocidad con textos del tamano de un fragmento (~400 tokens).
        var parrafo = "La investigación analiza el desarrollo del turismo rural en la región, considerando las políticas " +
                      "públicas, la participación de los productores locales y la demanda de los visitantes. ";
        var texto = string.Concat(Enumerable.Repeat(parrafo, 12));
        var muestra = Enumerable.Range(0, 16).Select(i => $"Fragmento {i}. {texto}").ToList();
        var tokens = tokenizador.Contar(muestra[0]);
        var cronometro = Stopwatch.StartNew();
        generador.Generar(muestra, ct);
        cronometro.Stop();
        var porTexto = cronometro.Elapsed.TotalSeconds / muestra.Count;
        log.LogInformation(
            "Velocidad: {Cantidad} textos de {Tokens} tokens en {Segundos:0.0} s = {PorTexto:0.00} s por fragmento. " +
            "Estimado para 5.364 (73 informes + 135 fichas): {Minutos:0} min.",
            muestra.Count, tokens, cronometro.Elapsed.TotalSeconds, porTexto, porTexto * 5364 / 60);

        log.Log(ok ? LogLevel.Information : LogLevel.Error, ok ? "Verificacion OK." : "La verificacion FALLO: no usar este modelo.");
        return ok;
    }
}
