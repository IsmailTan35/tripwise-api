using Microsoft.Extensions.AI;

namespace TripWise.AI.Clients;

/// <summary>
/// Ollama sohbet istemcisinin önündeki ince katman: altyapı hatalarını <c>AiUnavailableException</c>'a çevirir ve
/// yapılandırılmışsa <c>keep_alive</c> ekler. Akışlı (streaming) çağrılar olduğu gibi iletilir.
/// </summary>
internal sealed class OllamaChatClient(IChatClient inner, Uri endpoint, string defaultModel, string? keepAlive) : DelegatingChatClient(inner)
{
    private readonly ChatClientMetadata _metadata = new("ollama", endpoint, defaultModel);

    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        if (keepAlive is not null)
        {
            options = options?.Clone() ?? new ChatOptions();
            options.AdditionalProperties ??= [];
            options.AdditionalProperties.TryAdd("keep_alive", keepAlive);
        }

        try
        {
            return await base.GetResponseAsync(messages, options, cancellationToken);
        }
        catch (Exception exception) when (OllamaFailure.IsUnavailable(exception, cancellationToken))
        {
            throw OllamaFailure.Wrap(exception, "sohbet", options?.ModelId ?? defaultModel);
        }
    }

    public override object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceKey is null && serviceType == typeof(ChatClientMetadata)
            ? _metadata
            : base.GetService(serviceType, serviceKey);
}
