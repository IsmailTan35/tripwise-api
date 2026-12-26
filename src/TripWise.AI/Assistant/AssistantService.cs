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
/// The service that processes one user message of the assistant end to end:
/// (1) loads the conversation with an ownership check, (2) masks card data, (3) picks the model tier,
/// (4) runs the agent, (5) checks the answer, (6) persists the conversation and every model call.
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

    /// <summary>The answer returned when the model produced no text at all (and there is no draft either). Not a refusal text: the request was not refused, it could not be completed.</summary>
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

        // 1. Conversation: the filter includes UserId, so someone else's conversation is "not found". Even if the id is guessed it cannot be read.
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

        // 2. Card data is masked before it reaches the model and the database.
        var guardrails = new List<string>();
        var (message, redacted) = SensitiveDataRedactor.Redact(request.Message.Trim());

        if (redacted)
        {
            guardrails.Add(CardDataRedacted);
        }

        // 3. Routing: the tier of the previous assistant message is kept for short follow-up replies.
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

        // 4. Agent.
        var instructions = AssistantPrompt.Build(timeProvider);
        var messages = ConversationHistory.ToChatMessages(history, settings.HistoryTurns);
        messages.Add(new Microsoft.Extensions.AI.ChatMessage(Microsoft.Extensions.AI.ChatRole.User, message));

        AgentRunResult run;
        RoutingDecision? firstRouting = null;
        var firstRoutingCalls = 0;

        try
        {
            run = await agent.RunAsync(instructions, messages, routing, cancellationToken);

            // Escalation: if the fast tier answered a question that needs data without calling any tool, the answer is not
            // grounded in a tool result (in the evaluation it made up trips and rules in this case). The answer is discarded and the request
            // is rerun on the strong tier. The price is the latency of one model call; it is paid only in this case.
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
            // Model server is down: no half turn is written to the conversation (the user can resend the same message),
            // but the failed call is logged; the question "how often does the assistant go down" is answered from this table.
            LogAiUnavailable(logger, exception);
            AddCallLogs(conversation?.Id, userId, routing, firstRouting, firstRoutingCalls, now);
            await db.SaveChangesAsync(cancellationToken);
            return AssistantErrors.AiUnavailable();
        }

        // 5. Output check.
        var answer = run.Text.Trim();

        if (run.StepLimitReached)
        {
            guardrails.Add(StepLimit);
        }

        if (answer.Length == 0)
        {
            // If the model created the draft but could not write an answer (step limit, empty output) the user must not be left unaware of the draft:
            // the seat is held and the clock is running.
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
            // Fallback sources for an answer without citations: with a single search the top two chunks, with multiple searches (two companies,
            // two topics) the top chunk of each search.
            var fallback = turn.TopPassagesPerSearch(turn.PolicySearchCount > 1 ? 1 : SourceCitations.FallbackSourceCount);
            (answer, sources) = SourceCitations.Extract(answer, turn.Passages, fallback);
        }

        // 6. Persistence: the user message, tool calls, assistant answer and model calls are written with a single SaveChanges (a single
        // transaction); no half-finished turn can occur.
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
            // (ConversationId, Sequence) is unique: a concurrent second message to the same conversation tries to take the same sequence
            // number and the database rejects it. A race resolved by the database's uniqueness constraint, without holding a lock.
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

    /// <summary>Adds one <see cref="AiCallLog"/> row for every model call in this turn (does not save).</summary>
    /// <param name="firstRouting">If an escalation happened, the first (fast tier) decision; the first <paramref name="firstRoutingCalls"/> calls belong to it.</param>
    private void AddCallLogs(Guid? conversationId, Guid userId, RoutingDecision finalRouting, RoutingDecision? firstRouting, int firstRoutingCalls, DateTime createdAt)
    {
        for (var index = 0; index < turn.ModelCalls.Count; index++)
        {
            var call = turn.ModelCalls[index];

            // Each call is logged with its own tier: in an escalated request the discarded fast tier call is a cost too.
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

    // TripWise.AI does not reference SqlClient (it cannot look at the error number); the uniqueness violation is recognized by the index name.
    private static bool IsSequenceConflict(DbUpdateException exception) =>
        exception.InnerException?.Message.Contains("IX_AssistantMessages_ConversationId_Sequence", StringComparison.Ordinal) == true;

    [LoggerMessage(Level = LogLevel.Information, Message = "Asistan isteği yönlendirildi: katman={Tier} model={Model} kural={Rule}")]
    private static partial void LogRouted(ILogger logger, string tier, string model, string rule);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Asistan cevap üretemedi: sohbet modeline ulaşılamadı.")]
    private static partial void LogAiUnavailable(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Asistan cevabı çıktı denetimine takıldı ve değiştirildi: {Guardrail}. Modelin cevabı (ilk 400 karakter): {Blocked}")]
    private static partial void LogGuardrail(ILogger logger, string guardrail, string blocked);
}
