using Microsoft.Extensions.AI;

namespace TripWise.Tests.Shared;

/// <summary>
/// Ollama gerektirmeyen sahte sohbet modeli: her çağrıda sıradaki hazır yanıtı döner (araç çağrısı ya da metin) ve
/// kendisine gönderilen mesajları ve seçenekleri kaydeder. Araç döngüsü böylece CI'da da deterministik sınanır.
/// Birim ve entegrasyon test projeleri bu dosyayı paylaşır.
/// </summary>
internal sealed class ScriptedChatClient : IChatClient
{
    private readonly Queue<Func<IReadOnlyList<ChatMessage>, ChatResponse>> _script = new();
    private readonly List<RecordedCall> _calls = [];
    private int _callId;

    /// <summary>Betik bittiğinde her çağrıda dönecek yanıt; null ise betik bitince hata fırlatılır.</summary>
    public Func<IReadOnlyList<ChatMessage>, ChatResponse>? Fallback { get; set; }

    /// <summary>Verilirse her çağrı bu hatayı fırlatır (model sunucusu kapalı senaryosu).</summary>
    public Exception? Failure { get; set; }

    /// <summary>Verilirse model, bu görev tamamlanana kadar cevap vermez (eşzamanlı istek senaryosu).</summary>
    public Task? Gate { get; set; }

    public IReadOnlyList<RecordedCall> Calls => _calls;

    /// <summary>Model bir araç çağrısı ister.</summary>
    public ScriptedChatClient CallsTool(string name, params (string Key, object? Value)[] arguments)
    {
        _script.Enqueue(_ => ToolCall(name, arguments));
        return this;
    }

    /// <summary>Model son cevabını metin olarak verir.</summary>
    public ScriptedChatClient Says(string text)
    {
        _script.Enqueue(_ => Text(text));
        return this;
    }

    /// <summary>Yanıt, o ana kadarki mesajlara bakılarak üretilir (ör. önceki araç sonucundaki kimliği kullanmak için).</summary>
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

    /// <summary>Bir mesaj listesindeki son araç sonucunun metni (araç modele ne döndü?).</summary>
    public static string LastToolResult(IReadOnlyList<ChatMessage> messages) =>
        messages.SelectMany(m => m.Contents).OfType<FunctionResultContent>().Last().Result?.ToString() ?? string.Empty;

    private static ChatResponse Usage(ChatResponse response)
    {
        response.Usage = new UsageDetails { InputTokenCount = 100, OutputTokenCount = 20 };
        return response;
    }
}

/// <param name="Messages">Modele gönderilen mesajlar (sistem istemi seçeneklerdedir).</param>
internal sealed record RecordedCall(IReadOnlyList<ChatMessage> Messages, ChatOptions? Options)
{
    public IReadOnlyList<string> ToolNames => [.. (Options?.Tools ?? []).Select(tool => tool.Name)];
}
