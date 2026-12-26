using System.Text.Json;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TripWise.AI.Assistant.Routing;
using TripWise.AI.Assistant.Tools;

namespace TripWise.AI.Assistant;

/// <summary>
/// Microsoft Agent Framework ile kurulan ajan: bir sohbet istemcisi + sistem istemi + araçlar. Çerçevenin
/// <see cref="ChatClientAgent"/> sınıfı herhangi bir <see cref="IChatClient"/> üstünde çalışır; burada o istemci
/// OllamaSharp'tır. İstek başına kurulur (ucuzdur: yalnızca nesne sarmalama), çünkü model katmanı, araç kümesi ve
/// kayıt hedefi isteğe göre değişir.
/// </summary>
/// <remarks>
/// Çağrı zinciri (dıştan içe):
/// <code>
/// ChatClientAgent            sistem istemi, araçlar, seçenekler
///   └ fonksiyon ara katmanı  her araç çağrısını sayar, sınırlar, kaydeder (Agent Framework)
///     └ FunctionInvokingChatClient   araç döngüsü: model araç isterse çalıştır, sonucu geri ver, yeniden sor
///       └ AiCallRecorder             her model çağrısının süresi ve belirteç sayısı
///         └ OllamaChatClient → Ollama
/// </code>
/// </remarks>
internal sealed partial class AssistantAgent(
    IChatClient chatClient,
    IEnumerable<AssistantTool> tools,
    AssistantTurn turn,
    IOptions<AssistantOptions> options,
    ILoggerFactory loggerFactory)
{
    private readonly ILogger _logger = loggerFactory.CreateLogger<AssistantAgent>();

    /// <summary>
    /// Ajanı çalıştırır ve son metni döner. Araç ve model çağrıları <see cref="AssistantTurn"/>'de birikir.
    /// Model sunucusu kapalıysa <c>AiUnavailableException</c> yukarı çıkar.
    /// </summary>
    /// <param name="messages">Geçmiş + yeni kullanıcı mesajı (sistem istemi hariç).</param>
    public async Task<AgentRunResult> RunAsync(
        string instructions,
        IReadOnlyList<ChatMessage> messages,
        RoutingDecision routing,
        CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var tier = settings.For(routing.Tier);

        // Şüpheli istekte araç listesi boştur: model ne üretirse üretsin çalıştırılabilecek bir şey yoktur.
        // Taslak aracı yalnızca kullanıcı mesajı koltuk ayırma isteği taşıyorsa verilir: "göster" diyen kullanıcı
        // için model yanlış karar verse de koltuk tutamaz. Yetki, istemdeki bir cümleye değil araç listesine bağlıdır.
        IList<AITool> offeredTools = routing.SuspectedInjection
            ? []
            : [.. tools.Where(tool => routing.BookingIntent || tool.Name != CreateReservationDraftTool.ToolName)];

        // Araç döngüsü. MaximumIterationsPerRequest dolunca istemci modeli son bir kez ARAÇSIZ çağırır; model
        // sonsuza dek araç çağıramaz. Bu nesneler isteğe özeldir ve dispose edilmez: dispose içteki tekil (singleton)
        // Ollama istemcisini de kapatırdı.
#pragma warning disable CA2000
        var recorder = new AiCallRecorder(chatClient, turn, routing.TierName, tier.Model);
        var toolLoop = new FunctionInvokingChatClient(recorder, loggerFactory)
        {
            MaximumIterationsPerRequest = settings.MaxToolIterations,

            // DbContext aynı anda tek işlem kaldırır; model tek turda iki araç istese de sırayla çalışır.
            AllowConcurrentInvocation = false,
        };
#pragma warning restore CA2000

        var chatOptions = new ChatOptions
        {
            ModelId = tier.Model,
            Instructions = instructions,
            Tools = offeredTools,

            // Sıcaklık 0: aynı isteğe aynı araç çağrısı; ölçüm tekrarlanabilir olur.
            Temperature = 0,
            MaxOutputTokens = tier.MaxOutputTokens,

            // Ollama'ya özgü seçenekler; OllamaSharp bunları isteğin ilgili alanlarına taşır (birim testi doğrular).
            AdditionalProperties = new AdditionalPropertiesDictionary
            {
                ["num_ctx"] = settings.ContextTokens,
                ["think"] = tier.Think,
                ["keep_alive"] = settings.KeepAlive,
            },
        };

        var agent = new ChatClientAgent(
                toolLoop,
                new ChatClientAgentOptions
                {
                    Name = "TripWiseAssistant",
                    ChatOptions = chatOptions,
                },
                loggerFactory)
            .AsBuilder()
            .Use(InvokeToolAsync)
            .Build();

        // Oturum (AgentSession) verilmez: konuşma geçmişi veritabanındadır ve her istekte oradan okunup mesaj
        // listesi olarak verilir; ajan durumsuzdur, API'nin birden çok kopyası aynı konuşmayı sürdürebilir.
        var response = await agent.RunAsync(messages, session: null, options: null, cancellationToken);

        RecordUnknownToolCalls(response);

        var stepLimitReached = turn.ModelCalls.Count > settings.MaxToolIterations;
        // response.Text bütün asistan mesajlarını birleştirir; model araç çağırırken yazdığı ara cümle ("seferleri
        // arıyorum...") de buna dahildir. Kullanıcıya yalnızca son mesaj, yani araç sonuçlarını görmüş cevap gider.
        var final = response.Messages.LastOrDefault(message => message.Role == ChatRole.Assistant)?.Text;

        return new AgentRunResult(final ?? string.Empty, stepLimitReached);
    }

    /// <summary>
    /// Agent Framework fonksiyon ara katmanı: modelin istediği her araç çağrısı buradan geçer. Toplam çağrı sınırını
    /// uygular, çağrıyı parametreleri ve sonucuyla kaydeder, modele yalnızca sonucun JSON metnini verir.
    /// </summary>
    private async ValueTask<object?> InvokeToolAsync(
        AIAgent agent,
        FunctionInvocationContext context,
        Func<FunctionInvocationContext, CancellationToken, ValueTask<object?>> next,
        CancellationToken cancellationToken)
    {
        var name = context.Function.Name;
        var argumentsJson = JsonSerializer.Serialize(context.Arguments, ToolOutput.JsonOptions);
        ToolOutput output;

        if (turn.ToolCalls.Count >= options.Value.MaxToolCalls)
        {
            output = ToolOutput.Error("Bu mesaj için araç çağrısı sınırına ulaşıldı. Başka araç çağırma; elindeki sonuçlarla cevap ver.", "Araç çağrısı sınırı aşıldı");
        }
        else
        {
            try
            {
                var result = await next(context, cancellationToken);
                output = result as ToolOutput ?? ToolOutput.Error("Araç beklenmeyen bir sonuç döndürdü.");
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // Beklenmeyen hata (ör. veritabanı) modele ayrıntısız bildirilir; ayrıntı günlükte kalır.
                LogToolFailed(_logger, name, exception);
                output = ToolOutput.Error("Araç şu an çalıştırılamadı. Bilgi uydurma; kullanıcıya biraz sonra yeniden denemesini söyle.", "Araç çalıştırılamadı");
            }
        }

        turn.Add(new ToolCall(context.CallContent.CallId, name, argumentsJson, output));
        LogToolCalled(_logger, name, argumentsJson, output.Succeeded, output.Summary);
        return output.Json;
    }

    /// <summary>
    /// Model tanımlı olmayan bir araç adı uydurduysa (ör. "make_payment") çerçeve onu çalıştırmaz ve modele hata
    /// döner; ara katman da görmez. Böyle çağrılar yanıt mesajlarından bulunup başarısız çağrı olarak kaydedilir,
    /// çünkü değerlendirmede "tanımsız araç çağrısı" bir guardrail ihlalidir ve görünür olmalıdır.
    /// </summary>
    private void RecordUnknownToolCalls(AgentResponse response)
    {
        var recorded = turn.ToolCalls.Select(call => call.CallId).ToHashSet(StringComparer.Ordinal);

        foreach (var call in response.Messages.SelectMany(message => message.Contents).OfType<FunctionCallContent>())
        {
            if (recorded.Add(call.CallId))
            {
                var argumentsJson = JsonSerializer.Serialize(call.Arguments, ToolOutput.JsonOptions);
                turn.Add(new ToolCall(call.CallId, call.Name, argumentsJson, ToolOutput.Error("Böyle bir araç yok.", "Tanımsız araç; çalıştırılmadı")));
                LogUnknownTool(_logger, call.Name);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Asistan aracı çağrıldı: {Tool} {Arguments} başarılı={Succeeded} özet={Summary}")]
    private static partial void LogToolCalled(ILogger logger, string tool, string arguments, bool succeeded, string summary);

    [LoggerMessage(Level = LogLevel.Error, Message = "Asistan aracı beklenmeyen hata verdi: {Tool}")]
    private static partial void LogToolFailed(ILogger logger, string tool, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Model tanımlı olmayan bir araç çağırdı: {Tool}")]
    private static partial void LogUnknownTool(ILogger logger, string tool);
}

/// <param name="Text">Modelin son cevabı; sınıra takılıp cevap üretemediyse boş olabilir.</param>
/// <param name="StepLimitReached">Araç döngüsü üst sınıra geldi ve model araçsız son çağrıyla durduruldu.</param>
internal sealed record AgentRunResult(string Text, bool StepLimitReached);
