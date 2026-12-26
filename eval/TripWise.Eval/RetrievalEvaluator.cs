using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TripWise.Application.Common.Persistence;
using TripWise.Application.Features.Knowledge;

namespace TripWise.Eval;

/// <summary>A retrieval configuration under test.</summary>
internal sealed record RetrievalConfig(
    string Name,
    int ChunkSize,
    int ChunkOverlap,
    bool EmbedHeadings,
    bool Hybrid,
    bool UseCompanyFilter = true)
{
    public const int TopK = 6;

    /// <summary>The application's unconfigured (default) setting; marked with ★ in the report.</summary>
    public bool IsShippedDefault
    {
        get
        {
            var defaults = new KnowledgeOptions();
            return UseCompanyFilter
                && ChunkSize == defaults.ChunkSize
                && ChunkOverlap == defaults.ChunkOverlap
                && EmbedHeadings == defaults.EmbedHeadings
                && Hybrid == defaults.HybridSearch;
        }
    }

    public Dictionary<string, string?> ToSettings(double minSimilarity) => new()
    {
        ["Knowledge:ChunkSize"] = ChunkSize.ToString(CultureInfo.InvariantCulture),
        ["Knowledge:ChunkOverlap"] = ChunkOverlap.ToString(CultureInfo.InvariantCulture),
        ["Knowledge:EmbedHeadings"] = EmbedHeadings.ToString(),
        ["Knowledge:HybridSearch"] = Hybrid.ToString(),
        ["Knowledge:TopK"] = TopK.ToString(CultureInfo.InvariantCulture),
        ["Knowledge:MinSimilarity"] = minSimilarity.ToString(CultureInfo.InvariantCulture),
    };
}

internal sealed record RetrievalObservation(
    EvalSample Sample,
    IReadOnlyList<PolicyChunkHit> Hits,
    double? BestSimilarity,
    int? FirstRelevantRank,
    double Recall,
    long EmbeddingMs,
    long SearchMs);

internal sealed record RetrievalRun(
    RetrievalConfig Config,
    int ChunkCount,
    IngestionReport FirstIngestion,
    IngestionReport SecondIngestion,
    IReadOnlyList<RetrievalObservation> Observations)
{
    public IEnumerable<RetrievalObservation> Answerable => Observations.Where(o => o.Sample.IsAnswerable);

    public IEnumerable<RetrievalObservation> Unanswerable => Observations.Where(o => !o.Sample.IsAnswerable);

    public static double HitRate(IEnumerable<RetrievalObservation> observations, int k) =>
        Mean(observations, o => RetrievalMetrics.HitAt(o.FirstRelevantRank, k) ? 1 : 0);

    public static double Mrr(IEnumerable<RetrievalObservation> observations) =>
        Mean(observations, o => RetrievalMetrics.ReciprocalRank(o.FirstRelevantRank));

    public static double MeanRecall(IEnumerable<RetrievalObservation> observations) => Mean(observations, o => o.Recall);

    private static double Mean(IEnumerable<RetrievalObservation> observations, Func<RetrievalObservation, double> selector)
    {
        var list = observations.ToList();
        return list.Count == 0 ? 0 : list.Average(selector);
    }
}

internal static class RetrievalEvaluator
{
    public static async Task<RetrievalRun> RunAsync(
        EvalEnvironment environment,
        RetrievalConfig config,
        IReadOnlyList<EvalSample> samples,
        CancellationToken cancellationToken)
    {
        // Threshold 0: at this stage only ranking is measured; the similarities are used separately in the threshold analysis.
        await using var provider = environment.BuildServices(config.ToSettings(minSimilarity: 0));
        await using var scope = provider.CreateAsyncScope();

        var ingestion = scope.ServiceProvider.GetRequiredService<IKnowledgeIngestionService>();
        var first = Unwrap(await ingestion.IngestAsync(cancellationToken));
        var second = Unwrap(await ingestion.IngestAsync(cancellationToken));

        if (first.Failed > 0)
        {
            throw new InvalidOperationException($"İçe aktarmada hatalı belge var: {string.Join("; ", first.Documents.Where(d => d.Error is not null).Select(d => d.Error))}");
        }

        var chunkCount = await scope.ServiceProvider.GetRequiredService<IApplicationDbContext>().KnowledgeChunks.CountAsync(cancellationToken);
        var search = scope.ServiceProvider.GetRequiredService<IPolicySearch>();
        var observations = new List<RetrievalObservation>();

        foreach (var sample in samples)
        {
            var company = config.UseCompanyFilter ? sample.Company : null;
            var result = Unwrap(await search.SearchAsync(new PolicySearchQuery(sample.Question, company, RetrievalConfig.TopK), cancellationToken));

            var retrieved = result.Hits.Select(hit => new ExpectedSource(hit.FileName, hit.Section)).ToList();
            var expected = sample.ExpectedSources.ToHashSet();

            observations.Add(new RetrievalObservation(
                sample,
                result.Hits,
                result.BestSimilarity,
                RetrievalMetrics.FirstRelevantRank(retrieved, expected),
                RetrievalMetrics.RecallAt(retrieved, expected, RetrievalConfig.TopK),
                result.EmbeddingMs,
                result.SearchMs));
        }

        return new RetrievalRun(config, chunkCount, first, second, observations);
    }

    internal static T Unwrap<T>(Application.Common.Results.Result<T> result) =>
        result.IsSuccess
            ? result.Value
            : throw new InvalidOperationException($"{result.Error.Code}: {result.Error.Message}");
}
