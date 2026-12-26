using OllamaSharp.Models.Exceptions;
using TripWise.Application.Common.Ai;

namespace TripWise.AI.Clients;

/// <summary>Converts the infrastructure errors the Ollama client can throw into a single type (<see cref="AiUnavailableException"/>).</summary>
internal static class OllamaFailure
{
    /// <summary>
    /// Is the error of the "server unreachable / server could not serve the request" kind? The caller's own cancellation
    /// (the client dropped the connection) does not count; that propagates up as is.
    /// </summary>
    public static bool IsUnavailable(Exception exception, CancellationToken callerToken) => exception switch
    {
        // Connection refused, DNS failure, 5xx.
        HttpRequestException => true,

        // An HttpClient timeout arrives as TaskCanceledException; if the caller did not cancel, it is a timeout.
        OperationCanceledException => !callerToken.IsCancellationRequested,

        // The server responded but returned an error (e.g. model not loaded, out of memory).
        OllamaException or ResponseError => true,

        // The response stream was cut off midway.
        IOException => true,

        _ => false,
    };

    public static AiUnavailableException Wrap(Exception exception, string operation, string model) =>
        new($"Ollama {operation} çağrısı başarısız oldu (model: {model}): {exception.Message}", exception);
}
