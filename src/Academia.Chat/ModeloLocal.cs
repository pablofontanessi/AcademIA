using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;

namespace Academia.Chat;

/// <summary>Un modelo de lenguaje: recibe instrucciones y una conversacion, devuelve el texto de la respuesta.</summary>
public interface IModeloLenguaje
{
    /// <summary>"local" o "nube".</summary>
    string Proveedor { get; }

    string Modelo { get; }

    /// <param name="sistema">Instrucciones fijas (rol, reglas).</param>
    /// <param name="mensajes">Conversacion; el ultimo es del usuario.</param>
    Task<RespuestaModelo> GenerarAsync(string sistema, IReadOnlyList<MensajeChat> mensajes, int maxTokens, CancellationToken ct);
}

/// <summary>Error del modelo de lenguaje (no responde, respuesta invalida, clave faltante). La API lo devuelve como 503.</summary>
public sealed class ModeloNoDisponibleException(string mensaje, Exception? interna = null) : Exception(mensaje, interna);

/// <summary>
/// Modelo local por la API compatible con OpenAI (<c>POST {Url}/chat/completions</c>) que ofrecen llama.cpp (llama-server),
/// Ollama y LM Studio. No sale nada de la PC.
/// </summary>
public sealed partial class ModeloLocal(HttpClient http, IOptions<OpcionesChat> opciones) : IModeloLenguaje
{
    private readonly OpcionesModeloLocal _op = opciones.Value.Local;

    public string Proveedor => OpcionesChat.ProveedorLocal;
    public string Modelo => _op.Modelo;

    public async Task<RespuestaModelo> GenerarAsync(string sistema, IReadOnlyList<MensajeChat> mensajes, int maxTokens, CancellationToken ct)
    {
        var lista = new JsonArray { new JsonObject { ["role"] = "system", ["content"] = sistema } };
        foreach (var m in mensajes)
            lista.Add(new JsonObject { ["role"] = m.Rol == MensajeChat.Asistente ? "assistant" : "user", ["content"] = m.Texto });

        var cuerpo = new JsonObject
        {
            ["model"] = _op.Modelo,
            ["messages"] = lista,
            ["temperature"] = _op.Temperatura,
            ["max_tokens"] = maxTokens,
            ["stream"] = false
        };
        // llama-server (con --jinja) pasa esto a la plantilla de chat del modelo: Qwen3 responde sin la fase de "pensar".
        if (_op.DesactivarPensamiento) cuerpo["chat_template_kwargs"] = new JsonObject { ["enable_thinking"] = false };

        HttpResponseMessage r;
        try
        {
            r = await http.PostAsJsonAsync(_op.Url.TrimEnd('/') + "/chat/completions", cuerpo, ct);
        }
        catch (HttpRequestException e)
        {
            throw new ModeloNoDisponibleException(
                $"No responde el modelo local en {_op.Url}. Iniciarlo con herramientas\\entorno-dev\\iniciar-modelo-local.ps1.", e);
        }
        catch (TaskCanceledException e) when (!ct.IsCancellationRequested)
        {
            throw new ModeloNoDisponibleException($"El modelo local no respondio en {_op.TimeoutSegundos} s.", e);
        }

        var texto = await r.Content.ReadAsStringAsync(ct);
        if (!r.IsSuccessStatusCode)
            throw new ModeloNoDisponibleException($"El modelo local respondio {(int)r.StatusCode}: {Recortar(texto, 300)}");
        return Leer(texto);
    }

    /// <summary>Lee la respuesta de /chat/completions. Publico para las pruebas.</summary>
    public static RespuestaModelo Leer(string json)
    {
        try
        {
            var raiz = JsonNode.Parse(json)!;
            var contenido = raiz["choices"]?[0]?["message"]?["content"]?.GetValue<string>() ?? "";
            var uso = raiz["usage"];
            return new RespuestaModelo(
                SinPensamiento(contenido),
                uso?["prompt_tokens"]?.GetValue<int>() ?? 0,
                uso?["completion_tokens"]?.GetValue<int>() ?? 0);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException)
        {
            throw new ModeloNoDisponibleException($"Respuesta invalida del modelo local: {Recortar(json, 200)}", e);
        }
    }

    /// <summary>Algunos modelos dejan un bloque &lt;think&gt;...&lt;/think&gt; (vacio o no) antes de la respuesta.</summary>
    public static string SinPensamiento(string texto) => Pensamiento().Replace(texto, "").Trim();

    private static string Recortar(string s, int max) => s.Length > max ? s[..max] + "…" : s;

    [GeneratedRegex(@"<think>.*?</think>", RegexOptions.Singleline)]
    private static partial Regex Pensamiento();
}
