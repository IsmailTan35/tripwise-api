using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using TripWise.Application.Features.Knowledge;

namespace TripWise.Eval;

internal sealed record AnswerObservation(
    EvalSample Sample,
    KnowledgeAnswer Answer,
    IReadOnlyList<string> MissingFacts,
    IReadOnlyList<string> ForbiddenFound,
    bool AllSourcesCited,
    double SourcePrecision,
    long TotalMs)
{
    public int FactCount => Sample.MustInclude.Count;

    public int FactsFound => FactCount - MissingFacts.Count;
}

internal sealed record AnswerRun(double MinSimilarity, string? ChatModel, IReadOnlyList<AnswerObservation> Observations)
{
    public IEnumerable<AnswerObservation> Answerable => Observations.Where(o => o.Sample.IsAnswerable);

    public IEnumerable<AnswerObservation> Unanswerable => Observations.Where(o => !o.Sample.IsAnswerable);
}

internal static class AnswerEvaluator
{
    public static async Task<AnswerRun> RunAsync(
        EvalEnvironment environment,
        RetrievalConfig config,
        double minSimilarity,
        IReadOnlyList<EvalSample> samples,
        Action<string> progress,
        CancellationToken cancellationToken)
    {
        await using var provider = environment.BuildServices(config.ToSettings(minSimilarity));
        await using var scope = provider.CreateAsyncScope();

        // If the corpus has already been ingested with this configuration, nothing is re-embedded (idempotent).
        RetrievalEvaluator.Unwrap(await scope.ServiceProvider.GetRequiredService<IKnowledgeIngestionService>().IngestAsync(cancellationToken));

        var answers = scope.ServiceProvider.GetRequiredService<IKnowledgeAnswerService>();
        var observations = new List<AnswerObservation>();
        string? model = null;

        foreach (var sample in samples)
        {
            var started = Stopwatch.GetTimestamp();
            var answer = RetrievalEvaluator.Unwrap(await answers.AskAsync(
                new AskKnowledgeRequest { Question = sample.Question, Company = sample.Company },
                cancellationToken));
            var totalMs = (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds;

            model ??= answer.Diagnostics.Model;

            var cited = answer.Sources.Select(source => new ExpectedSource(source.FileName, source.Section)).ToHashSet();
            var expected = sample.ExpectedSources.ToHashSet();

            observations.Add(new AnswerObservation(
                sample,
                answer,
                [.. sample.MustInclude.Where(fact => !EvalTextNormalizer.Contains(answer.Answer, fact))],
                [.. sample.MustNotInclude.Where(phrase => EvalTextNormalizer.Contains(answer.Answer, phrase))],
                AllSourcesCited: expected.Count > 0 && expected.All(cited.Contains),
                SourcePrecision: cited.Count == 0 ? 0 : cited.Count(expected.Contains) / (double)cited.Count,
                totalMs));

            progress($"  {sample.Id}: {(answer.Answered ? "cevaplandı" : $"reddedildi ({answer.Diagnostics.RefusedBy})")} {totalMs} ms");
        }

        return new AnswerRun(minSimilarity, model, observations);
    }
}
