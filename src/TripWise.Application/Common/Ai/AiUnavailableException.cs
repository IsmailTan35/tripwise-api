namespace TripWise.Application.Common.Ai;

/// <summary>
/// Thrown when the model server (Ollama) cannot be reached or cannot fulfil the request: connection
/// refused, timeout, model not loaded. The AI client wrappers translate provider-specific errors into this single type,
/// so the upper layers (search, answer generation, assistant) can return 503 without knowing HTTP or Ollama details.
/// </summary>
public sealed class AiUnavailableException : Exception
{
    public AiUnavailableException()
    {
    }

    public AiUnavailableException(string message)
        : base(message)
    {
    }

    public AiUnavailableException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
