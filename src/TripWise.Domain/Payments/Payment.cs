using TripWise.Domain.Common;

namespace TripWise.Domain.Payments;

/// <summary>A payment attempt for a reservation.</summary>
public sealed class Payment : Entity
{
    private Payment()
    {
    }

    public Payment(Guid reservationId, decimal amount, string provider, DateTime utcNow, string currency = Money.DefaultCurrency)
    {
        ReservationId = Guard.NotEmpty(reservationId, nameof(reservationId));
        Provider = Guard.NotBlank(provider, nameof(provider));
        Currency = Guard.NotBlank(currency, nameof(currency));

        if (amount <= 0)
        {
            throw new DomainException("payment_amount_invalid", "Ödeme tutarı pozitif olmalıdır.");
        }

        Amount = Money.Round(amount);
        CreatedAt = utcNow;
    }

    public Guid ReservationId { get; private set; }

    public decimal Amount { get; private set; }

    public string Currency { get; private set; } = Money.DefaultCurrency;

    public PaymentStatus Status { get; private set; } = PaymentStatus.Pending;

    /// <summary>Name of the payment provider (e.g. "fake").</summary>
    public string Provider { get; private set; } = null!;

    /// <summary>The transaction id returned by the provider.</summary>
    public string? ProviderReference { get; private set; }

    public string? FailureReason { get; private set; }

    public decimal RefundedAmount { get; private set; }

    public DateTime CreatedAt { get; private set; }

    public DateTime? CompletedAt { get; private set; }

    public DateTime? RefundedAt { get; private set; }

    public void MarkSucceeded(string providerReference, DateTime utcNow)
    {
        EnsurePending();
        Status = PaymentStatus.Succeeded;
        ProviderReference = Guard.NotBlank(providerReference, nameof(providerReference));
        CompletedAt = utcNow;
    }

    public void MarkFailed(string reason, DateTime utcNow)
    {
        EnsurePending();
        Status = PaymentStatus.Failed;
        FailureReason = reason;
        CompletedAt = utcNow;
    }

    public void Refund(decimal amount, DateTime utcNow)
    {
        if (Status != PaymentStatus.Succeeded)
        {
            throw new DomainException("payment_not_refundable", "Yalnızca başarılı ödeme iade edilebilir.");
        }

        if (amount <= 0 || amount > Amount)
        {
            throw new DomainException("refund_amount_invalid", "İade tutarı 0 ile ödeme tutarı arasında olmalıdır.");
        }

        Status = PaymentStatus.Refunded;
        RefundedAmount = Money.Round(amount);
        RefundedAt = utcNow;
    }

    private void EnsurePending()
    {
        if (Status != PaymentStatus.Pending)
        {
            throw new DomainException("payment_not_pending", "Ödeme zaten sonuçlanmış.");
        }
    }
}
