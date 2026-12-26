using TripWise.Domain.Common;

namespace TripWise.Application.Features.Reservations;

/// <summary>
/// Per-company cancellation deductions. The source of the numbers is the <c>docs/policies/*-iade-iptal.md</c> documents; the
/// values are not hard-coded, they are read from the <c>Refunds</c> configuration section (company slug → tiers).
/// </summary>
public sealed class RefundPolicyOptions
{
    public const string SectionName = "Refunds";

    /// <summary>The key is the company slug (<c>poyraz</c>, <c>ege-yildizi</c>, <c>bozkir</c>).</summary>
    public Dictionary<string, RefundPolicy> Companies { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// For companies with no rule defined. If empty (the default), a ticket of such a company cannot be cancelled through
    /// the API: a rate that is not in the document is not made up.
    /// </summary>
    public RefundPolicy? Default { get; init; }

    public RefundPolicy? Find(string companySlug) =>
        Companies.TryGetValue(companySlug, out var policy) ? policy : Default;
}

public sealed class RefundPolicy
{
    /// <summary>The tiers; their order does not matter. A cancellation that falls into no tier (too close to departure) gets no refund.</summary>
    public IList<RefundTier> Tiers { get; init; } = [];
}

/// <summary>"If there are at least <see cref="MinHoursBeforeDeparture"/> hours to departure, the deduction is <see cref="DeductionPercent"/>".</summary>
public sealed class RefundTier
{
    public double MinHoursBeforeDeparture { get; init; }

    public decimal DeductionPercent { get; init; }
}

public sealed record RefundQuote(decimal DeductionPercent, decimal DeductionAmount, decimal RefundAmount, TimeSpan TimeBeforeDeparture);

public static class RefundCalculator
{
    /// <summary>
    /// Picks the tier that matches the time left to departure. The documents' wording "12 saat veya daha fazla" includes
    /// the boundary (time left ≥ threshold). If several tiers match, the one with the largest threshold (the best for the passenger) applies.
    /// </summary>
    public static RefundQuote Quote(RefundPolicy policy, decimal paidAmount, DateTime departureAtUtc, DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(policy);

        var remaining = departureAtUtc - utcNow;

        var tier = policy.Tiers
            .Where(t => remaining >= TimeSpan.FromHours(t.MinHoursBeforeDeparture))
            .MaxBy(t => t.MinHoursBeforeDeparture);

        // A departed trip or a cancellation that falls into no tier: no refund.
        var deductionPercent = remaining <= TimeSpan.Zero || tier is null
            ? 100m
            : Math.Clamp(tier.DeductionPercent, 0m, 100m);

        var deduction = Money.Round(paidAmount * deductionPercent / 100m);
        return new RefundQuote(deductionPercent, deduction, paidAmount - deduction, remaining);
    }
}
