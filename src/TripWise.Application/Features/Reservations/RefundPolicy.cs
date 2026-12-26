using TripWise.Domain.Common;

namespace TripWise.Application.Features.Reservations;

/// <summary>
/// Firma bazında iptal kesintileri. Sayıların kaynağı <c>docs/policies/*-iade-iptal.md</c> belgeleridir; değerler
/// koda gömülmez, <c>Refunds</c> yapılandırma bölümünden okunur (firma slug'ı → basamaklar).
/// </summary>
public sealed class RefundPolicyOptions
{
    public const string SectionName = "Refunds";

    /// <summary>Anahtar firma slug'ıdır (<c>poyraz</c>, <c>ege-yildizi</c>, <c>bozkir</c>).</summary>
    public Dictionary<string, RefundPolicy> Companies { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Kuralı tanımlı olmayan firmalar için. Boşsa (varsayılan) böyle bir firmanın bileti API'den iptal edilemez:
    /// belgede olmayan bir oran uydurulmaz.
    /// </summary>
    public RefundPolicy? Default { get; init; }

    public RefundPolicy? Find(string companySlug) =>
        Companies.TryGetValue(companySlug, out var policy) ? policy : Default;
}

public sealed class RefundPolicy
{
    /// <summary>Basamaklar; sırası önemli değildir. Hiçbir basamağa girmeyen (kalkışa çok yakın) iptalde iade yoktur.</summary>
    public IList<RefundTier> Tiers { get; init; } = [];
}

/// <summary>"Kalkışa en az <see cref="MinHoursBeforeDeparture"/> saat varsa kesinti <see cref="DeductionPercent"/>".</summary>
public sealed class RefundTier
{
    public double MinHoursBeforeDeparture { get; init; }

    public decimal DeductionPercent { get; init; }
}

public sealed record RefundQuote(decimal DeductionPercent, decimal DeductionAmount, decimal RefundAmount, TimeSpan TimeBeforeDeparture);

public static class RefundCalculator
{
    /// <summary>
    /// Kalkışa kalan süreye uyan basamağı seçer. Belgelerdeki "12 saat veya daha fazla" ifadesi sınırı içerir
    /// (kalan süre ≥ eşik). Birden çok basamak uyuyorsa eşiği en büyük olan (yolcu için en iyisi) geçerlidir.
    /// </summary>
    public static RefundQuote Quote(RefundPolicy policy, decimal paidAmount, DateTime departureAtUtc, DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(policy);

        var remaining = departureAtUtc - utcNow;

        var tier = policy.Tiers
            .Where(t => remaining >= TimeSpan.FromHours(t.MinHoursBeforeDeparture))
            .MaxBy(t => t.MinHoursBeforeDeparture);

        // Kalkmış sefer ya da hiçbir basamağa girmeyen iptal: iade yok.
        var deductionPercent = remaining <= TimeSpan.Zero || tier is null
            ? 100m
            : Math.Clamp(tier.DeductionPercent, 0m, 100m);

        var deduction = Money.Round(paidAmount * deductionPercent / 100m);
        return new RefundQuote(deductionPercent, deduction, paidAmount - deduction, remaining);
    }
}
