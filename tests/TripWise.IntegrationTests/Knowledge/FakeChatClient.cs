using Microsoft.Extensions.AI;

namespace TripWise.IntegrationTests.Knowledge;

/// <summary>Fake chat model that returns a predetermined answer and records the messages sent to it.</summary>
internal sealed class FakeChatClient : IChatClient
{
    private readonly List<IReadOnlyList<ChatMessage>> _calls = [];

    /// <summary>The text the model will return (the RAG service expects JSON).</summary>
    public string Reply { get; set; } = """{"answerable": true, "answer": "Sahte cevap.", "sources": [1]}""";

    public IReadOnlyList<IReadOnlyList<ChatMessage>> Calls => _calls;

    public ChatOptions? LastOptions { get; private set; }

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        _calls.Add([.. messages]);
        LastOptions = options;

        return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, Reply)) { ModelId = "fake-chat" });
    }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Sahte model akışlı cevap üretmez.");

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose()
    {
    }
}
