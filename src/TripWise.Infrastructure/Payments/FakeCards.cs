namespace TripWise.Infrastructure.Payments;

/// <summary>
/// Card numbers the fake payment service recognises (in the style of Stripe's test cards). All of them pass the
/// Luhn check. Any valid number not in the list counts as successful.
/// </summary>
public static class FakeCards
{
    /// <summary>Succeeds.</summary>
    public const string Success = "4242424242424242";

    /// <summary>Declined: <c>card_declined</c>.</summary>
    public const string Declined = "4000000000000002";

    /// <summary>Declined: <c>insufficient_funds</c>.</summary>
    public const string InsufficientFunds = "4000000000009995";

    /// <summary>Never responds; no charge is made. The caller's timeout kicks in.</summary>
    public const string Timeout = "4000000000000044";

    /// <summary>
    /// The charge is made but the response "gets lost" (the first call times out). The next call with the same
    /// idempotency key returns the completed charge. Simulates the "outcome unknown" case.
    /// </summary>
    public const string LostResponse = "4000000000000051";

    /// <summary>Succeeds but slowly (<see cref="FakePaymentOptions.SlowCardDelayMilliseconds"/>); for race tests.</summary>
    public const string Slow = "4000000000000069";
}

public sealed class FakePaymentOptions
{
    public const string SectionName = "Payments:Fake";

    public int SlowCardDelayMilliseconds { get; init; } = 1500;
}
