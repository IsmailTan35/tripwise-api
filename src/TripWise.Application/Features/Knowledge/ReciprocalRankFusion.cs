namespace TripWise.Application.Features.Knowledge;

/// <summary>
/// Reciprocal Rank Fusion: birbirine benzemeyen puanları (kosinüs uzaklığı, BM25) karşılaştırmak yerine yalnızca
/// sıraları birleştirir. Bir öğenin puanı, geçtiği her sıralamadaki <c>1 / (k + sıra)</c> değerlerinin toplamıdır.
/// </summary>
public static class ReciprocalRankFusion
{
    /// <summary>
    /// Sıralamaları birleştirir; sonuç puana göre azalan sıradadır. Eşit puanda, ilk sıralamada önce gelen öndedir
    /// (sonuç her çalıştırmada aynıdır).
    /// </summary>
    // "where T : notnull": T bir sözlük anahtarı olarak kullanıldığı için null olamaz (TypeScript'teki NonNullable<T>).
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
