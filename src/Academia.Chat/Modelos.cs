namespace Academia.Chat;

/// <summary>Seccion "Chat" de appsettings.json.</summary>
public sealed class OpcionesChat
{
    public const string Seccion = "Chat";
    public const string ProveedorLocal = "local";
    public const string ProveedorNube = "nube";

    /// <summary>"local" (llama.cpp en esta PC) o "nube" (Claude, API de Anthropic).</summary>
    public string Proveedor { get; set; } = ProveedorLocal;

    /// <summary>Fragmentos que se le pasan al modelo como fuentes. Menos = respuesta mas rapida en local.</summary>
    public int MaxFragmentos { get; set; } = 5;

    /// <summary>Largo maximo de cada fragmento (los fragmentos tienen ~400 tokens, unos 1.800 caracteres).</summary>
    public int MaxCaracteresPorFragmento { get; set; } = 1500;

    /// <summary>Largo maximo de la respuesta, en tokens.</summary>
    public int MaxTokensRespuesta { get; set; } = 700;

    /// <summary>Mensajes anteriores de la conversacion que se le pasan al modelo (para preguntas de seguimiento).</summary>
    public int MaxHistorial { get; set; } = 4;

    /// <summary>Texto del informe que se usa para resumir un proyecto (CU-04).</summary>
    public int MaxCaracteresResumen { get; set; } = 9000;

    public OpcionesModeloLocal Local { get; set; } = new();
    public OpcionesModeloNube Nube { get; set; } = new();
}

/// <summary>Modelo local servido por llama.cpp (llama-server) u otro servidor compatible con la API de OpenAI (Ollama, LM Studio).</summary>
public sealed class OpcionesModeloLocal
{
    public string Url { get; set; } = "http://127.0.0.1:8081/v1";

    /// <summary>Nombre que se informa en las respuestas (llama-server sirve un solo modelo y no lo necesita).</summary>
    public string Modelo { get; set; } = "Qwen3-4B-Q4_K_M";

    public double Temperatura { get; set; } = 0.2;

    /// <summary>En CPU una respuesta puede tardar minutos.</summary>
    public int TimeoutSegundos { get; set; } = 600;

    /// <summary>Qwen3 "piensa" antes de responder: mejora poco en este uso y en CPU triplica el tiempo. Se desactiva.</summary>
    public bool DesactivarPensamiento { get; set; } = true;
}

/// <summary>Claude por la API de Anthropic. La clave va en la variable de entorno ANTHROPIC_API_KEY, nunca en el archivo.</summary>
public sealed class OpcionesModeloNube
{
    /// <summary>claude-opus-5-5 (mejor calidad), claude-sonnet-5-5 o claude-haiku-5-5 (el mas economico).</summary>
    public string Modelo { get; set; } = "claude-opus-5-5";

    /// <summary>Profundidad del razonamiento: low, medium, high. Para responder sobre fuentes alcanza low.</summary>
    public string Esfuerzo { get; set; } = "low";

    public int TimeoutSegundos { get; set; } = 120;
}

/// <summary>Un mensaje de la conversacion.</summary>
/// <param name="Rol">"usuario" o "asistente".</param>
public sealed record MensajeChat(string Rol, string Texto)
{
    public const string Usuario = "usuario";
    public const string Asistente = "asistente";
}

/// <summary>Lo que devuelve un modelo de lenguaje.</summary>
/// <param name="Rechazada">True si el modelo se nego a responder (filtros de seguridad del proveedor).</param>
public sealed record RespuestaModelo(string Texto, int TokensEntrada, int TokensSalida, bool Rechazada = false);

/// <summary>Una fuente que se le paso al modelo, con su numero de cita.</summary>
public sealed record FuenteChat(
    int Numero,
    long ChunkId,
    int IdInv,
    string TituloProyecto,
    int? Anio,
    string? Seccion,
    int? Pagina,
    string? Enlace,
    bool Citada);

/// <summary>Respuesta de /api/chat.</summary>
/// <param name="SinEvidencia">No hubo resultados sobre el tema: la respuesta es el mensaje fijo y no se llamo al modelo.</param>
/// <param name="ConsultaBusqueda">Lo que se busco en el indice (puede incluir la pregunta anterior si era un seguimiento).</param>
public sealed record RespuestaChat(
    string Respuesta,
    bool SinEvidencia,
    IReadOnlyList<FuenteChat> Fuentes,
    string ConsultaBusqueda,
    string Proveedor,
    string Modelo,
    int TokensEntrada,
    int TokensSalida,
    int MilisegundosBusqueda,
    int MilisegundosModelo);

/// <summary>Respuesta de /api/proyectos/{id}/resumen (CU-04).</summary>
/// <param name="BasadoEn">"informe final" o "ficha del proyecto" (si no tiene informe).</param>
/// <param name="Paginas">Paginas del informe que se usaron, con su enlace.</param>
public sealed record ResumenProyecto(
    int IdInv,
    string Titulo,
    string Resumen,
    string BasadoEn,
    IReadOnlyList<PaginaUsada> Paginas,
    string Proveedor,
    string Modelo,
    int TokensEntrada,
    int TokensSalida,
    int MilisegundosModelo);

public sealed record PaginaUsada(int Numero, string Seccion, string Enlace);
