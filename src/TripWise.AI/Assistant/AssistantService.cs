using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TripWise.AI.Assistant.Guardrails;
using TripWise.AI.Assistant.Routing;
using TripWise.AI.Assistant.Tools;
using TripWise.Application.Common.Ai;
using TripWise.Application.Common.Persistence;
using TripWise.Application.Common.Results;
using TripWise.Application.Common.Security;
using TripWise.Application.Features.Assistant;
using TripWise.Application.Features.Knowledge;
using TripWise.Domain.Assistant;

namespace TripWise.AI.Assistant;

/// <summary>
/// Asistanın bir kullanıcı mesajını baştan sona işleyen servis:
/// (1) konuşmayı sahiplik denetimiyle yükler, (2) kart bilgisini maskeler, (3) model katmanını seçer,
/// (4) ajanı çalıştırır, (5) cevabı denetler, (6) konuşmayı ve her model çağrısını kaydeder.
/// </summary>
internal sealed partial class AssistantService(
    IApplicationDbContext db,
    ICurrentUser currentUser,
    AssistantAgent agent,
    AssistantTurn turn,
    CatalogLookup catalog,
    TimeProvider timeProvider,
    IOptions<AssistantOptions> options,
    ILogger<AssistantService> logger) : IAssistantService
{
    public const string CardDataRedacted = "card_data_redacted";
    public const string ToolsDisabled = "tools_disabled_suspected_injection";
    public const string StepLimit = "step_limit";
    public const string EmptyAnswer = "empty_answer";

    /// <summary>Model hiç metin üretmediğinde (taslak da yokken) dönen cevap. Ret metni değildir: istek reddedilmedi, tamamlanamadı.</summary>
    public const string EmptyAnswerReply =
        "Bu isteğe şu an cevap üretemedim. İsteği biraz daha dar yazıp yeniden dener misiniz (ör. tek sefer, tek tarih)?";

    public const string StepLimitReply =
        "Bu isteği tamamlamak için gereken adım sayısı sınırı aştı. İsteği daha dar yazıp yeniden dener misiniz (ör. tek tarih, tek güzergâh)?";

    private const string Operation = "assistant.chat";
    private const int TitleLength = 80;

    public async Task<Result<AssistantChatResponse>> ChatAsync(AssistantChatRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var userId = currentUser.RequireUserId();
        var settings = options.Value;
        var now = timeProvider.GetUtcNow().UtcDateTime;

        // 1. Konuşma: süzgeçte UserId var, yani başkasının konuşması "bulunamaz". Kimlik tahmin edilse bile okunamaz.
        AssistantConversation? conversation = null;
        List<AssistantMessage> history = [];

        if (request.ConversationId is { } conversationId)
        {
            conversation = await db.AssistantConversations
                .FirstOrDefaultAsync(c => c.Id == conversationId && c.UserId == userId, cancellationToken);

            if (conversation is null)
            {
                return AssistantErrors.ConversationNotFound(conversationId);
            }

            history = await db.AssistantMessages
                .AsNoTracking()
                .Where(m => m.ConversationId == conversationId)
                .OrderBy(m => m.Sequence)
                .ToListAsync(cancellationToken);
        }

        // 2. Kart bilgisi modele ve veritabanına ulaşmadan maskelenir.
        var guardrails = new List<string>();
        var (message, redacted) = SensitiveDataRedactor.Redact(request.Message.Trim());

        if (redacted)
        {
            guardrails.Add(CardDataRedacted);
        }

        // 3. Yönlendirme: önceki asistan mesajının katmanı kısa devam cevaplarında korunur.
        var previousTier = history.LastOrDefault(m => m.Role == AssistantMessageRole.Assistant) is { } last
            && ConversationHistory.ReadMetadata(last)?.Tier == "strong"
                ? ModelTier.Strong
                : (ModelTier?)null;

        var routing = ModelRouter.Route(message, previousTier);
        turn.Routing = routing;

        if (routing.SuspectedInjection)
        {
            guardrails.Add(ToolsDisabled);
        }

        var tier = settings.For(routing.Tier);
        LogRouted(logger, routing.TierName, tier.Model, routing.Rule);

        // 4. Ajan.
        var instructions = AssistantPrompt.Build(timeProvider);
        var messages = ConversationHistory.ToChatMessages(history, settings.HistoryTurns);
        messages.Add(new Microsoft.Extensions.AI.ChatMessage(Microsoft.Extensions.AI.ChatRole.User, message));

        AgentRunResult run;
        RoutingDecision? firstRouting = null;
        var firstRoutingCalls = 0;

        try
        {
            run = await agent.RunAsync(instructions, messages, routing, cancellationToken);

            // Yükseltme: hızlı katman veri gerektiren bir soruya hiç araç çağırmadan cevap verdiyse cevap araç
            // sonucuna dayanmıyordur (değerlendirmede bu durumda sefer ve kural uydurdu). Cevap atılır ve istek
            // güçlü katmanda yeniden çalıştırılır. Bedeli bir model çağrısı kadar gecikmedir; yalnızca bu durumda ödenir.
            if (routing.Tier == ModelTier.Fast
                && turn.ToolCalls.Count == 0
                && ModelRouter.NamesCatalogData(message, await catalog.GetCitiesAsync(cancellationToken)))
            {
                firstRouting = routing;
                firstRoutingCalls = turn.ModelCalls.Count;
                routing = ModelRouter.Escalate(routing);
                turn.Routing = routing;
                tier = settings.For(routing.Tier);
                LogRouted(logger, routing.TierName, tier.Model, routing.Rule);

                run = await agent.RunAsync(instructions, messages, routing, cancellationToken);
            }
        }
        catch (AiUnavailableException exception)
        {
            // Model sunucusu kapalı: konuşmaya yarım bir tur yazılmaz (kullanıcı aynı mesajı yeniden gönderebilir),
            // ama başarısız çağrı kaydı tutulur; "asistan ne sıklıkla düşüyor" sorusu bu tablodan cevaplanır.
            LogAiUnavailable(logger, exception);
            AddCallLogs(conversation?.Id, userId, routing, firstRouting, firstRoutingCalls, now);
            await db.SaveChangesAsync(cancellationToken);
            return AssistantErrors.AiUnavailable();
        }

        // 5. Çıktı denetimi.
        var answer = run.Text.Trim();

        if (run.StepLimitReached)
        {
            guardrails.Add(StepLimit);
        }

        if (answer.Length == 0)
        {
            // Model taslağı oluşturup cevap yazamadıysa (adım sınırı, boş çıktı) kullanıcı taslaktan habersiz kalmasın:
            // koltuk tutuldu ve süre işliyor.
            if (turn.Drafts.Count > 0)
            {
                answer = OutputGuard.DescribeDraft(turn.Drafts[0]);
            }
            else if (run.StepLimitReached)
            {
                answer = StepLimitReply;
            }
            else
            {
                guardrails.Add(EmptyAnswer);
                answer = EmptyAnswerReply;
            }
        }

        var (checkedAnswer, triggered) = OutputGuard.Check(answer, instructions, turn.Drafts, turn.SawConfirmedReservation);
        IReadOnlyList<KnowledgeSource> sources = [];

        if (triggered is not null)
        {
            guardrails.Add(triggered);
            answer = checkedAnswer;
            LogGuardrail(logger, triggered, run.Text.Length <= 400 ? run.Text : run.Text[..400]);
        }
        else
        {
            // Atıfsız cevapta yedek kaynaklar: tek arama varsa en iyi iki parça, birden çok arama varsa (iki firma,
            // iki konu) her aramanın en iyi parçası.
            var fallback = turn.TopPassagesPerSearch(turn.PolicySearchCount > 1 ? 1 : SourceCitations.FallbackSourceCount);
            (answer, sources) = SourceCitations.Extract(answer, turn.Passages, fallback);
        }

        // 6. Kayıt: kullanıcı mesajı, araç çağrıları, asistan cevabı ve model çağrıları tek SaveChanges ile (tek
        // transaction) yazılır; yarım kalmış tur oluşmaz.
        if (conversation is null)
        {
            conversation = new AssistantConversation
            {
                UserId = userId,
                Title = message.Length <= TitleLength ? message : message[..TitleLength],
                CreatedAt = now,
            };

            db.AssistantConversations.Add(conversation);
        }

        var sequence = history.Count == 0 ? 0 : history[^1].Sequence;

        db.AssistantMessages.Add(new AssistantMessage
        {
            ConversationId = conversation.Id,
            Sequence = ++sequence,
            Role = AssistantMessageRole.User,
            Content = message,
            CreatedAt = now,
        });

        foreach (var call in turn.ToolCalls)
        {
            db.AssistantMessages.Add(ConversationHistory.ToolRow(conversation.Id, ++sequence, call, now));
        }

        var finishedAt = timeProvider.GetUtcNow().UtcDateTime;

        var reply = new AssistantMessage
        {
            ConversationId = conversation.Id,
            Sequence = ++sequence,
            Role = AssistantMessageRole.Assistant,
            Content = answer,
            Metadata = ConversationHistory.SerializeMetadata(
                new AssistantMessageMetadata(routing.TierName, tier.Model, routing.Describe(), sources, guardrails, turn.Drafts)),
            CreatedAt = finishedAt,
        };

        db.AssistantMessages.Add(reply);
        conversation.LastMessageAt = finishedAt;
        AddCallLogs(conversation.Id, userId, routing, firstRouting, firstRoutingCalls, now);

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsSequenceConflict(exception))
        {
            // (ConversationId, Sequence) tekildir: aynı konuşmaya eşzamanlı ikinci mesaj aynı sıra numarasını almaya
            // çalışır ve veritabanı reddeder. Kilit tutmadan, veritabanının tekillik kuralıyla çözülen bir yarış.
            return AssistantErrors.ConversationBusy();
        }

        var usage = new AssistantUsageDto(
            turn.ModelCalls.Count,
            turn.ModelCalls.Sum(c => c.PromptTokens),
            turn.ModelCalls.Sum(c => c.CompletionTokens),
            turn.ModelCalls.Sum(c => (long)c.LatencyMs),
            turn.ModelCalls.Sum(c => tier.EstimateCost(c.PromptTokens, c.CompletionTokens)));

        return new AssistantChatResponse(
            conversation.Id,
            reply.Id,
            answer,
            [.. turn.ToolCalls.Select(ConversationHistory.ToDto)],
            sources,
            new AssistantRoutingDto(routing.TierName, tier.Model, routing.Describe()),
            usage,
            guardrails,
            turn.Drafts);
    }

    public async Task<Result<AssistantConversationDto>> GetConversationAsync(Guid conversationId, CancellationToken cancellationToken)
    {
        var userId = currentUser.RequireUserId();

        var conversation = await db.AssistantConversations
            .AsNoTracking()
            .Where(c => c.Id == conversationId && c.UserId == userId)
            .Select(c => new { c.Id, c.Title, c.CreatedAt, c.LastMessageAt })
            .FirstOrDefaultAsync(cancellationToken);

        if (conversation is null)
        {
            return AssistantErrors.ConversationNotFound(conversationId);
        }

        var rows = await db.AssistantMessages
            .AsNoTracking()
            .Where(m => m.ConversationId == conversationId)
            .OrderBy(m => m.Sequence)
            .ToListAsync(cancellationToken);

        return new AssistantConversationDto(
            conversation.Id,
            conversation.Title,
            conversation.CreatedAt,
            conversation.LastMessageAt,
            ConversationHistory.ToDtos(rows));
    }

    /// <summary>Bu turdaki her model çağrısı için bir <see cref="AiCallLog"/> satırı ekler (kaydetmez).</summary>
    /// <param name="firstRouting">Yükseltme olduysa ilk (hızlı katman) karar; ilk <paramref name="firstRoutingCalls"/> çağrı ona aittir.</param>
    private void AddCallLogs(Guid? conversationId, Guid userId, RoutingDecision finalRouting, RoutingDecision? firstRouting, int firstRoutingCalls, DateTime createdAt)
    {
        for (var index = 0; index < turn.ModelCalls.Count; index++)
        {
            var call = turn.ModelCalls[index];

            // Her çağrı kendi katmanıyla kayda geçer: yükseltilen istekte atılan hızlı katman çağrısı da maliyettir.
            var routing = firstRouting is not null && index < firstRoutingCalls ? firstRouting : finalRouting;
            var tier = options.Value.For(routing.Tier);

            db.AiCallLogs.Add(new AiCallLog
            {
                ConversationId = conversationId,
                UserId = userId,
                Operation = Operation,
                Model = call.Model,
                Tier = routing.TierName,
                PromptTokens = call.PromptTokens,
                CompletionTokens = call.CompletionTokens,
                LatencyMs = call.LatencyMs,
                EstimatedCost = tier.EstimateCost(call.PromptTokens, call.CompletionTokens),
                RoutingReason = routing.Describe(),
                Succeeded = call.Succeeded,
                Error = call.Error is { Length: > 2000 } error ? error[..2000] : call.Error,
                CreatedAt = createdAt,
            });
        }
    }

    // TripWise.AI, SqlClient'a başvurmaz (hata numarasına bakamaz); tekillik ihlali indeks adından tanınır.
    private static bool IsSequenceConflict(DbUpdateException exception) =>
        exception.InnerException?.Message.Contains("IX_AssistantMessages_ConversationId_Sequence", StringComparison.Ordinal) == true;

    [LoggerMessage(Level = LogLevel.Information, Message = "Asistan isteği yönlendirildi: katman={Tier} model={Model} kural={Rule}")]
    private static partial void LogRouted(ILogger logger, string tier, string model, string rule);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Asistan cevap üretemedi: sohbet modeline ulaşılamadı.")]
    private static partial void LogAiUnavailable(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Asistan cevabı çıktı denetimine takıldı ve değiştirildi: {Guardrail}. Modelin cevabı (ilk 400 karakter): {Blocked}")]
    private static partial void LogGuardrail(ILogger logger, string guardrail, string blocked);
}
