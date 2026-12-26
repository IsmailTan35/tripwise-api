namespace TripWise.Application.Features.Payments;

/// <summary>Card details. Passed only to the provider; never stored and never logged.</summary>
public sealed record PaymentCard(string Number, string HolderName, int ExpiryMonth, int ExpiryYear, string Cvv);

/// <param name="IdempotencyKey">
/// The key passed to the provider: a second charge request with the same key does not charge again, it returns
/// the result of the first (providers such as Stripe and iyzico support this). This is what makes it safe to
/// retry after a timeout.
/// </param>
public sealed record ChargeRequest(string IdempotencyKey, decimal Amount, string Currency, PaymentCard Card, string Description);

public sealed record ChargeResult(bool Succeeded, string? Reference, string? DeclineCode, string? DeclineMessage)
{
    public static ChargeResult Success(string reference) => new(true, reference, null, null);

    public static ChargeResult Declined(string code, string message) => new(false, null, code, message);
}

public sealed record RefundRequest(string IdempotencyKey, string ChargeReference, decimal Amount);

public sealed record RefundResult(bool Succeeded, string? Reference, string? Error);

/// <summary>
/// The payment provider. Its implementation is in Infrastructure (a fake service for now); a test adapter for a real
/// provider can be added behind the same interface. The caller manages the timeout: when <paramref name="cancellationToken"/>
/// is cancelled the implementation throws <see cref="OperationCanceledException"/>.
/// </summary>
public interface IPaymentGateway
{
    /// <summary>The name written to the <c>Payment.Provider</c> column (e.g. "fake").</summary>
    string Name { get; }

    Task<ChargeResult> ChargeAsync(ChargeRequest request, CancellationToken cancellationToken);

    Task<RefundResult> RefundAsync(RefundRequest request, CancellationToken cancellationToken);
}
