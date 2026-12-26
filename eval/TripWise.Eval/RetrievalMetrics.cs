namespace TripWise.Eval;

/// <summary>
/// Arama ölçütleri. Bir sonuç, beklenen (dosya, bölüm) çiftlerinden biriyle eşleşiyorsa "ilgili"dir.
/// </summary>
internal static class RetrievalMetrics
{
    /// <summary>İlk ilgili sonucun sırası (1'den başlar); hiç yoksa null.</summary>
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

    /// <summary>İsabet@K: ilk K sonuçta en az bir ilgili parça var mı.</summary>
    public static bool HitAt(int? firstRelevantRank, int k) => firstRelevantRank is { } rank && rank <= k;

    /// <summary>Karşılıklı sıra: ilk ilgili sonuç 1. sıradaysa 1, 2. sıradaysa 0,5...; yoksa 0. Ortalaması MRR'dir.</summary>
    public static double ReciprocalRank(int? firstRelevantRank) => firstRelevantRank is { } rank ? 1.0 / rank : 0;

    /// <summary>Kapsama@K: beklenen kaynakların ilk K sonuçta bulunan oranı (birden çok belge gerektiren sorular için).</summary>
    public static double RecallAt(IReadOnlyList<ExpectedSource> retrieved, IReadOnlyCollection<ExpectedSource> expected, int k)
    {
        if (expected.Count == 0)
        {
            return 0;
        }

        var top = retrieved.Take(k).ToHashSet();
        return expected.Count(top.Contains) / (double)expected.Count;
    }

    /// <summary>Yüzdelik değer (en yakın sıra yöntemi); boş listede 0.</summary>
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
