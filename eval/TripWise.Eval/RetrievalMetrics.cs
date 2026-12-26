namespace TripWise.Eval;

/// <summary>
/// Retrieval metrics. A result is "relevant" if it matches one of the expected (file, section) pairs.
/// </summary>
internal static class RetrievalMetrics
{
    /// <summary>Rank of the first relevant result (1-based); null if there is none.</summary>
    public static int? FirstRelevantRank(IReadOnlyList<ExpectedSource> retrieved, IReadOnlyCollection<ExpectedSource> expected)
    {
        for (var i = 0; i < retrieved.Count; i++)
        {
            if (expected.Contains(retrieved[i]))
            {
                return i + 1;
            }
        }

        return null;
    }

    /// <summary>Hit@K: whether there is at least one relevant passage in the first K results.</summary>
    public static bool HitAt(int? firstRelevantRank, int k) => firstRelevantRank is { } rank && rank <= k;

    /// <summary>Reciprocal rank: 1 if the first relevant result is at rank 1, 0.5 at rank 2...; 0 if there is none. Its mean is the MRR.</summary>
    public static double ReciprocalRank(int? firstRelevantRank) => firstRelevantRank is { } rank ? 1.0 / rank : 0;

    /// <summary>Recall@K: the share of expected sources found in the first K results (for questions that need more than one document).</summary>
    public static double RecallAt(IReadOnlyList<ExpectedSource> retrieved, IReadOnlyCollection<ExpectedSource> expected, int k)
    {
        if (expected.Count == 0)
        {
            return 0;
        }

        var top = retrieved.Take(k).ToHashSet();
        return expected.Count(top.Contains) / (double)expected.Count;
    }

    /// <summary>Percentile value (nearest-rank method); 0 for an empty list.</summary>
    public static long Percentile(IEnumerable<long> values, double percentile)
    {
        var sorted = values.Order().ToList();

        if (sorted.Count == 0)
        {
            return 0;
        }

        var index = (int)Math.Ceiling(percentile / 100.0 * sorted.Count) - 1;
        return sorted[Math.Clamp(index, 0, sorted.Count - 1)];
    }
}
