namespace TripWise.AI.Clients;

/// <summary>
/// The "Ai" configuration section: model server and model names. The server address can also be given through the <c>OLLAMA_BASE_URL</c>
/// environment variable (compose uses this) and, if given, takes precedence over the <see cref="OllamaBaseUrl"/> value.
/// </summary>
public sealed class AiOptions
{
    public const string SectionName = "Ai";

    /// <summary>The key that sits outside any section in configuration (same as the environment variable name).</summary>
    public const string OllamaBaseUrlKey = "OLLAMA_BASE_URL";

    public string OllamaBaseUrl { get; set; } = "http://localhost:11434";

    /// <summary>Embedding model. The vector size must match the database column (vector(1024)).</summary>
    public string EmbeddingModel { get; set; } = "bge-m3";

    /// <summary>
    /// Default chat model. A different model for a single call can be chosen with <c>ChatOptions.ModelId</c>
    /// (the assistant's tiers can use the same client with different models).
    /// </summary>
    public string ChatModel { get; set; } = "gemma3:4b";

    public int EmbeddingTimeoutSeconds { get; set; } = 60;

    /// <summary>On a cold start, loading the model into memory is also included in this time.</summary>
    public int ChatTimeoutSeconds { get; set; } = 120;

    /// <summary>Time allowed to connect to the server; if Ollama is down the request turns into a 503 within this time.</summary>
    public int ConnectTimeoutSeconds { get; set; } = 5;

    /// <summary>
    /// How long the model stays in memory after a request (Ollama <c>keep_alive</c>, e.g. "2m"). If empty the server's
    /// default applies. Since the server is shared with RagLLM, it is left untouched by default.
    /// </summary>
    public string? KeepAlive { get; set; }
}
