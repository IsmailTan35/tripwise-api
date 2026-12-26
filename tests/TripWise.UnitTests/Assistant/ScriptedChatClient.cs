using Microsoft.Extensions.AI;

namespace TripWise.Tests.Shared;

/// <summary>
/// A fake chat model that needs no Ollama: on each call it returns the next canned response (tool call or text) and
/// records the messages and options sent to it. This way the tool loop is tested deterministically in CI as well.
/// The unit and integration test projects share this file.
/// </summary>
internal sealed class ScriptedChatClient : IChatClient
{
    private readonly Queue<Func<IReadOnlyList<ChatMessage>, ChatResponse>> _script = new();
    private readonly List<RecordedCall> _calls = [];
    private int _callId;

    /// <summary>The response returned on every call once the script is exhausted; if null, an error is thrown when the script ends.</summary>
    public Func<IReadOnlyList<ChatMessage>, ChatResponse>? Fallback { get; set; }

    /// <summary>If set, every call throws this error (the model-server-down scenario).</summary>
    public Exception? Failure { get; set; }

    /// <summary>If set, the model does not answer until this task completes (the concurrent-request scenario).</summary>
    public Task? Gate { get; set; }

    public IReadOnlyList<RecordedCall> Calls => _calls;

    /// <summary>The model asks for a tool call.</summary>
    public ScriptedChatClient CallsTool(string name, params (string Key, object? Value)[] arguments)
    {
        _script.Enqueue(_ => ToolCall(name, arguments));
        return this;
    }

    /// <summary>The model gives its final answer as text.</summary>
    public ScriptedChatClient Says(string text)
    {
        _script.Enqueue(_ => Text(text));
        return this;
    }

    /// <summary>The response is produced by looking at the messages so far (e.g. to use the id from the previous tool result).</summary>
    public ScriptedChatClient Then(Func<IReadOnlyList<ChatMessage>, ChatResponse> respond)
    {
        _script.Enqueue(respond);
        return this;
    }

    public ChatResponse ToolCall(string name, params (string Key, object? Value)[] arguments) =>
        Usage(new ChatResponse(new ChatMessage(
            ChatRole.Assistant,
            [new FunctionCallContent($"call-{++_callId}", name, arguments.ToDictionary(a => a.Key, a => a.Value))])));

    public static ChatResponse Text(string text) => Usage(new ChatResponse(new ChatMessage(ChatRole.Assistant, text)));

    public async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var snapshot = messages.ToList();
        _calls.Add(new RecordedCall(snapshot, options));

        if (Gate is not null)
        {
            await Gate.WaitAsync(cancellationToken);
        }

        if (Failure is not null)
        {
            throw Failure;
        }

        var respond = _script.Count > 0
            ? _script.Dequeue()
            : Fallback ?? throw new InvalidOperationException("Sahte modelin betiği bitti; beklenenden fazla çağrı yapıldı.");

        var response = respond(snapshot);
        response.ModelId = options?.ModelId ?? "scripted";
        return response;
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

    /// <summary>The text of the last tool result in a message list (what did the tool return to the model?).</summary>
    public static string LastToolResult(IReadOnlyList<ChatMessage> messages) =>
        messages.SelectMany(m => m.Contents).OfType<FunctionResultContent>().Last().Result?.ToString() ?? string.Empty;

    private static ChatResponse Usage(ChatResponse response)
    {
        response.Usage = new UsageDetails { InputTokenCount = 100, OutputTokenCount = 20 };
        return response;
    }
}

/// <param name="Messages">The messages sent to the model (the system prompt is in the options).</param>
internal sealed record RecordedCall(IReadOnlyList<ChatMessage> Messages, ChatOptions? Options)
{
    public IReadOnlyList<string> ToolNames => [.. (Options?.Tools ?? []).Select(tool => tool.Name)];
}
