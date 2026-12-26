namespace TripWise.Application.Features.Knowledge;

/// <summary>
/// Reciprocal Rank Fusion: instead of comparing dissimilar scores (cosine distance, BM25) it fuses only the
/// ranks. An item's score is the sum of the <c>1 / (k + rank)</c> values over every ranking it appears in.
/// </summary>
public static class ReciprocalRankFusion
{
    /// <summary>
    /// Fuses the rankings; the result is in descending order of score. On a tie, the item that comes first in the first
    /// ranking wins (the result is the same on every run).
    /// </summary>
    // "where T : notnull": T cannot be null because it is used as a dictionary key (NonNullable<T> in TypeScript).
    public static IReadOnlyList<FusedItem<T>> Fuse<T>(IReadOnlyList<IReadOnlyList<T>> rankings, int k)
        where T : notnull
    {
        ArgumentNullException.ThrowIfNull(rankings);
        ArgumentOutOfRangeException.ThrowIfNegative(k);

        var scores = new Dictionary<T, double>();
        var firstSeen = new Dictionary<T, int>();

        foreach (var ranking in rankings)
        {
            for (var index = 0; index < ranking.Count; index++)
            {
                var item = ranking[index];
                var rank = index + 1;

                scores[item] = scores.GetValueOrDefault(item) + (1.0 / (k + rank));
                firstSeen.TryAdd(item, firstSeen.Count);
            }
        }

        return [.. scores
            .OrderByDescending(pair => pair.Value)
            .ThenBy(pair => firstSeen[pair.Key])
            .Select(pair => new FusedItem<T>(pair.Key, pair.Value))];
    }
}

public readonly record struct FusedItem<T>(T Item, double Score);
