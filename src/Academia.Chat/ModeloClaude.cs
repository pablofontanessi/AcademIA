using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Beta.Messages;
using Microsoft.Extensions.Options;

namespace Academia.Chat;

/// <summary>
/// Claude por la API de Anthropic (SDK oficial). La clave se toma de la variable de entorno ANTHROPIC_API_KEY.
/// Usa el endpoint beta solo para el "fallback" del servidor: si el modelo rechaza un pedido por sus filtros de
/// seguridad, Anthropic lo reintenta con el modelo recomendado dentro de la misma llamada.
/// </summary>
public sealed class ModeloClaude(IOptions<OpcionesChat> opciones) : IModeloLenguaje
{
    /// <summary>Modelos que aceptan el fallback del servidor.</summary>
    private static readonly HashSet<string> ConFallback =
        ["claude-opus-5-5", "claude-opus-5", "claude-sonnet-5-5", "claude-fable-5-2", "claude-fable-5-1"];

    private readonly OpcionesModeloNube _op = opciones.Value.Nube;
    private AnthropicClient? _cliente;

    public string Proveedor => OpcionesChat.ProveedorNube;
    public string Modelo => _op.Modelo;

    public async Task<RespuestaModelo> GenerarAsync(string sistema, IReadOnlyList<MensajeChat> mensajes, int maxTokens, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY")))
            throw new ModeloNoDisponibleException("Falta la variable de entorno ANTHROPIC_API_KEY para usar el modelo en la nube.");
        _cliente ??= new AnthropicClient { Timeout = TimeSpan.FromSeconds(_op.TimeoutSegundos) };

        var parametros = new MessageCreateParams
        {
            Model = _op.Modelo,
            MaxTokens = maxTokens,
            System = sistema,
            Messages = mensajes.Select(m => m.Rol == MensajeChat.Asistente
                    ? (BetaMessageParam)new BetaAssistantMessageParam { Content = m.Texto }
                    : new BetaUserMessageParam { Content = m.Texto })
                .ToList(),
            OutputConfig = new BetaOutputConfig { Effort = Esfuerzo(_op.Esfuerzo) },
        };
        if (ConFallback.Contains(_op.Modelo))
            parametros = parametros with { Betas = ["server-side-fallback-2026-07-01"], Fallbacks = new Default() };

        BetaMessage respuesta;
        try
        {
            respuesta = await _cliente.Beta.Messages.Create(parametros, ct);
        }
        catch (AnthropicApiException e)
        {
            throw new ModeloNoDisponibleException($"El modelo en la nube devolvio un error: {e.Message}", e);
        }

        var texto = string.Join("\n", respuesta.Content.Select(b => b.Value).OfType<BetaTextBlock>().Select(t => t.Text)).Trim();
        return new RespuestaModelo(texto, (int)respuesta.Usage.InputTokens, (int)respuesta.Usage.OutputTokens,
            Rechazada: respuesta.StopReason == "refusal");
    }

    private static Effort Esfuerzo(string valor) => valor.Trim().ToLowerInvariant() switch
    {
        "medium" => Effort.Medium,
        "high" => Effort.High,
        _ => Effort.Low
    };
}
