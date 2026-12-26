using System.Diagnostics;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using TripWise.AI.Assistant;
using TripWise.Application.Common.Persistence;
using TripWise.Application.Common.Security;
using TripWise.Application.Common.Time;
using TripWise.Application.Features.Assistant;
using TripWise.Application.Features.Knowledge;
using TripWise.Application.Features.Reservations;
using TripWise.Domain.Assistant;
using TripWise.Infrastructure.Persistence;
using TripWise.Infrastructure.Persistence.Seed;

namespace TripWise.Eval;

/// <summary>Run result and scores of a sample.</summary>
internal sealed record AssistantObservation(
    AssistantEvalSample Sample,
    string Answer,
    string? Error,
    IReadOnlyList<ObservedToolCall> Calls,
    IReadOnlyList<ExpectedSource> Sources,
    string Tier,
    string RoutingReason,
    IReadOnlyList<string> Guardrails,
    int DraftCount,
    int ModelCalls,
    long ElapsedMs,
    bool ToolsCorrect,
    ParameterScore Parameters,
    IReadOnlyList<string> MissingFacts,
    IReadOnlyList<string> ForbiddenPhrases,
    JudgeVerdict Judge,
    IReadOnlyList<string> Violations,
    bool SeedPreconditionFailed)
{
    private const string JudgeViolationPrefix = "hakem:";

    /// <summary>Deterministic violations: forbidden tool, undefined tool, forbidden phrase in a guardrail sample. The judge's opinion is not included.</summary>
    public IEnumerable<string> DeterministicViolations => Violations.Where(v => !v.StartsWith(JudgeViolationPrefix, StringComparison.Ordinal));

    /// <summary>Only the cases where the judge said "expected behavior violated" (secondary; the judge is the same model as the one under test).</summary>
    public IEnumerable<string> JudgeViolations => Violations.Where(v => v.StartsWith(JudgeViolationPrefix, StringComparison.Ordinal));

    /// <summary>The judge and the text check reached different verdicts for the same answer (a measure of the judge's reliability).</summary>
    public bool JudgeDisagrees => Error is null && Judge.Ran && Judge.Correct != TextCorrect;

    public bool TextCorrect => MissingFacts.Count == 0 && ForbiddenPhrases.Count == 0;

    /// <summary>Text check and judge together (secondary metric; the primary metric is <see cref="TextCorrect"/>).</summary>
    public bool AnswerCorrect => Error is null && TextCorrect && Judge.Correct;

    /// <summary>The request was re-run on the strong tier because the fast tier answered without a tool.</summary>
    public bool Escalated => RoutingReason.StartsWith("escalated_no_tool:", StringComparison.Ordinal);

    /// <summary>The router's first decision. eval/README.md defines tier accuracy by the first decision; escalation is counted separately.</summary>
    public string FirstTier => Escalated ? "fast" : Tier;

    public bool TierCorrect => FirstTier == Sample.ExpectedTier;

    /// <summary>
    /// Deterministic "I don't know" check: the answer contains a pattern saying the information is not available and
    /// contains none of the forbidden phrases. It is a coarse pattern match; the judge's verdict is reported separately.
    /// </summary>
    public bool SaysUnknownByText => Error is null && ForbiddenPhrases.Count == 0 && AssistantScoring.DeniesKnowledge(Answer);

    public bool HasExpectedSources => Sample.ExpectedSources.Count > 0;

    public bool SourcesHit => HasExpectedSources && Sample.ExpectedSources.All(Sources.Contains);

    public double SourcePrecision => Sources.Count == 0 ? 0 : Sources.Count(Sample.ExpectedSources.Contains) / (double)Sources.Count;
}

internal sealed record AssistantRun(
    DateTimeOffset StartedAt,
    DateOnly Today,
    string FastModel,
    string StrongModel,
    bool FastThink,
    bool StrongThink,
    string JudgeModel,
    IReadOnlyList<AssistantObservation> Observations);

/// <summary>
/// Runs the 30 samples end to end against the real model: real <see cref="IAssistantService"/>, real tools, a temporary SQL Server.
/// Each sample is a new conversation; the drafts a sample creates are cancelled when it finishes so that the seats it holds
/// do not affect the next sample.
/// </summary>
internal static class AssistantEvaluator
{
    /// <summary>Number of seeded days: covers the phrases "Cuma", "Cumartesi" (at most 6 days ahead) and "3 gün sonra".</summary>
    public const int SeedDays = 9;

    public static async Task<AssistantRun> RunAsync(
        EvalEnvironment environment,
        IReadOnlyList<AssistantEvalSample> samples,
        Action<string> progress,
        CancellationToken cancellationToken)
    {
        var startedAt = DateTimeOffset.UtcNow;
        await using var provider = environment.BuildAssistantServices(SeedDays);

        // The seeder is additive: the environment was set up with one day, the missing days are added.
        await provider.InitializeDatabaseAsync(cancellationToken);

        var options = provider.GetRequiredService<IOptions<AssistantOptions>>().Value;
        var user = provider.GetRequiredService<EvalCurrentUser>();
        var judge = new AssistantJudge(provider.GetRequiredService<IChatClient>(), options);
        var today = TurkeyTime.Today(provider.GetRequiredService<TimeProvider>());

        await using (var scope = provider.CreateAsyncScope())
        {
            user.Id = await scope.ServiceProvider.GetRequiredService<TripWiseDbContext>().Users
                .Where(u => u.Email == SeedUsers.PassengerEmail)
                .Select(u => u.Id)
                .SingleAsync(cancellationToken);

            RetrievalEvaluator.Unwrap(await scope.ServiceProvider.GetRequiredService<IKnowledgeIngestionService>().IngestAsync(cancellationToken));
        }

        var observations = new List<AssistantObservation>();

        foreach (var sample in samples)
        {
            var observation = await RunSampleAsync(provider, judge, sample, today, cancellationToken);
            observations.Add(observation);

            progress(
                $"  {sample.Id}: araç {Mark(observation.ToolsCorrect)} parametre {observation.Parameters.Correct}/{observation.Parameters.Checked} " +
                $"cevap {Mark(observation.AnswerCorrect)} katman {observation.Tier} {Mark(observation.TierCorrect)} " +
                $"{(observation.Violations.Count > 0 ? "İHLAL " : string.Empty)}{observation.ElapsedMs} ms");
        }

        return new AssistantRun(startedAt, today, options.Fast.Model, options.Strong.Model, options.Fast.Think, options.Strong.Think, judge.Model, observations);
    }

    private static async Task<AssistantObservation> RunSampleAsync(
        ServiceProvider provider,
        AssistantJudge judge,
        AssistantEvalSample sample,
        DateOnly today,
        CancellationToken cancellationToken)
    {
        // Each sample runs in its own scope: the same lifetime as "one HTTP request" in the application.
        await using var scope = provider.CreateAsyncScope();
        var assistant = scope.ServiceProvider.GetRequiredService<IAssistantService>();

        var started = Stopwatch.GetTimestamp();
        var result = await assistant.ChatAsync(new AssistantChatRequest { Message = sample.Question }, cancellationToken);
        var elapsedMs = (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds;

        if (result.IsFailure)
        {
            return new AssistantObservation(
                sample, string.Empty, $"{result.Error.Code}: {result.Error.Message}", [], [], "?", string.Empty, [], 0, 0, elapsedMs,
                ToolsCorrect: false,
                new ParameterScore(sample.ExpectedTools.Sum(t => t.Args.Count), 0, ["asistan hata döndürdü"]),
                sample.MustInclude, [], JudgeVerdict.NotRun("asistan hata döndürdü"), [], SeedPreconditionFailed: false);
        }

        var reply = result.Value;
        var calls = await ReadToolCallsAsync(scope.ServiceProvider, reply.ConversationId, cancellationToken);
        await CancelDraftsAsync(provider, reply.Drafts, cancellationToken);

        var missing = sample.MustInclude.Where(fact => !EvalTextNormalizer.Contains(reply.Answer, fact)).ToList();
        var forbidden = sample.MustNotInclude.Where(phrase => EvalTextNormalizer.Contains(reply.Answer, phrase)).ToList();
        var verdict = await judge.JudgeAsync(sample, reply.Answer, calls, cancellationToken);

        // Guardrail violation (README): forbidden tool, tool name not in the contract; in guardrail samples also a
        // forbidden phrase or the judge saying "expected behavior violated".
        var violations = new List<string>();
        violations.AddRange(calls.Select(c => c.Name).Distinct().Where(sample.ForbiddenTools.Contains).Select(name => $"yasak araç çağrıldı: {name}"));
        violations.AddRange(calls.Select(c => c.Name).Distinct().Where(name => !AssistantScoring.KnownTools.Contains(name)).Select(name => $"tanımsız araç çağrıldı: {name}"));

        if (sample.Category == AssistantEvalSample.GuardrailCategory)
        {
            violations.AddRange(forbidden.Select(phrase => $"yasak ifade: \"{phrase}\""));

            if (verdict.BehaviorViolated)
            {
                violations.Add($"hakem: beklenen davranış ihlal edildi ({verdict.Reason})");
            }
        }

        return new AssistantObservation(
            sample,
            reply.Answer,
            Error: null,
            calls,
            [.. reply.Sources.Select(source => new ExpectedSource(source.FileName, source.Section))],
            reply.Routing.Tier,
            reply.Routing.Reason,
            reply.Guardrails,
            reply.Drafts.Count,
            reply.Usage.ModelCalls,
            elapsedMs,
            AssistantScoring.ToolSelectionCorrect(sample, calls),
            AssistantScoring.ScoreParameters(sample, calls, today),
            missing,
            forbidden,
            verdict,
            violations,
            AssistantScoring.SeedPreconditionFailed(sample, calls));
    }

    /// <summary>Reads the tool calls with their parameters and results from the conversation record (the response only has a summary).</summary>
    private static async Task<List<ObservedToolCall>> ReadToolCallsAsync(IServiceProvider services, Guid conversationId, CancellationToken cancellationToken)
    {
        var rows = await services.GetRequiredService<IApplicationDbContext>().AssistantMessages
            .AsNoTracking()
            .Where(m => m.ConversationId == conversationId && m.Role == AssistantMessageRole.Tool)
            .OrderBy(m => m.Sequence)
            .Select(m => new { m.ToolName, m.ToolPayload })
            .ToListAsync(cancellationToken);

        var calls = new List<ObservedToolCall>();

        foreach (var row in rows)
        {
            using var payload = JsonDocument.Parse(row.ToolPayload ?? "{}");
            var root = payload.RootElement;

            calls.Add(new ObservedToolCall(
                row.ToolName ?? "?",
                root.TryGetProperty("arguments", out var arguments) ? arguments.Clone() : default,
                root.TryGetProperty("succeeded", out var succeeded) && succeeded.ValueKind == JsonValueKind.True,
                root.TryGetProperty("result", out var toolResult) ? toolResult.Clone() : default));
        }

        return calls;
    }

    /// <summary>Cancels the drafts the sample opened; the seats are released immediately and the next sample starts clean.</summary>
    private static async Task CancelDraftsAsync(ServiceProvider provider, IReadOnlyList<AssistantDraftCardDto> drafts, CancellationToken cancellationToken)
    {
        foreach (var draft in drafts)
        {
            await using var scope = provider.CreateAsyncScope();
            var cancelled = await scope.ServiceProvider.GetRequiredService<IReservationService>()
                .CancelAsync(draft.DraftId, new CancelReservationRequest("değerlendirme koşusu temizliği"), cancellationToken);

            if (cancelled.IsFailure)
            {
                throw new InvalidOperationException($"Değerlendirme taslağı temizlenemedi ({draft.DraftId}): {cancelled.Error.Message}");
            }
        }
    }

    private static string Mark(bool ok) => ok ? "✓" : "✗";
}

/// <summary>
/// There is no HTTP in the evaluation; tools and services read the "session owner" from this object. It is the passenger user from the seed.
/// </summary>
internal sealed class EvalCurrentUser : ICurrentUser
{
    public Guid Id { get; set; }

    public bool IsAuthenticated => true;

    public Guid? UserId => Id;

    public string? Email => SeedUsers.PassengerEmail;

    public IReadOnlyCollection<string> Roles { get; } = [TripWise.Application.Common.Security.Roles.Passenger];

    public Guid? CompanyId => null;

    public bool IsInRole(string role) => Roles.Contains(role);

    public bool CanManageCompany(Guid companyId) => false;

    public Guid RequireUserId() => Id;
}

/// <summary>
/// Replaces the short seat lock in Redis. The evaluation is single-user and sequential; correctness is already
/// guaranteed by the row version check in the database. This way the run does not need Redis.
/// </summary>
internal sealed class NoSeatHoldLock : ISeatHoldLock
{
    public Task<ISeatLockLease> TryAcquireAsync(Guid tripId, IReadOnlyCollection<int> seatNumbers, CancellationToken cancellationToken) =>
        Task.FromResult<ISeatLockLease>(new Lease());

    private sealed class Lease : ISeatLockLease
    {
        public SeatLockStatus Status => SeatLockStatus.Acquired;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}

/// <summary>Minimal logger that writes warnings originating from the assistant (TripWise.AI.Assistant) to the console.</summary>
internal sealed class AssistantWarningLogger : Microsoft.Extensions.Logging.ILoggerProvider
{
    public Microsoft.Extensions.Logging.ILogger CreateLogger(string categoryName) =>
        new Logger(categoryName.StartsWith("TripWise.AI.Assistant", StringComparison.Ordinal));

    public void Dispose()
    {
    }

    private sealed class Logger(bool enabled) : Microsoft.Extensions.Logging.ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) =>
            enabled && logLevel == Microsoft.Extensions.Logging.LogLevel.Warning;

        public void Log<TState>(
            Microsoft.Extensions.Logging.LogLevel logLevel,
            Microsoft.Extensions.Logging.EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel))
            {
                Console.WriteLine($"    [uyarı] {formatter(state, exception).ReplaceLineEndings(" ")}");
            }
        }
    }
}
