using Microsoft.Extensions.Options;
using TripWise.Application.Features.Payments;

namespace TripWise.Infrastructure.Payments;

/// <summary>
/// In-memory fake payment provider. Behaviour is determined by the card (<see cref="FakeCards"/>); there is no
/// randomness. Like real providers it honours the idempotency key: a second charge request with the same key does not
/// charge again, it returns the first one. It is a singleton and is thread-safe.
/// </summary>
internal sealed class FakePaymentGateway(IOptions<FakePaymentOptions> options, TimeProvider timeProvider) : IPaymentGateway
{
    public const string ProviderName = "fake";

    // Plain dictionaries guarded by "lock": the "does the key exist, add it if not" step must be one unit and it must
    // be known who added it (ConcurrentDictionary.GetOrAdd does not tell that).
    private readonly Lock _gate = new();
    private readonly Dictionary<string, FakeCharge> _chargesByKey = new(StringComparer.Ordinal);
    private readonly Dictionary<string, FakeRefund> _refundsByKey = new(StringComparer.Ordinal);

    public string Name => ProviderName;

    /// <summary>Completed charges (for the tests' "exactly one charge" assertion).</summary>
    public IReadOnlyList<FakeCharge> Charges
    {
        get
        {
            lock (_gate)
            {
                return [.. _chargesByKey.Values];
            }
        }
    }

    public IReadOnlyList<FakeRefund> Refunds
    {
        get
        {
            lock (_gate)
            {
                return [.. _refundsByKey.Values];
            }
        }
    }

    public async Task<ChargeResult> ChargeAsync(ChargeRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var card = request.Card;

        switch (card.Number)
        {
            case FakeCards.Timeout:
                // Never returns; OperationCanceledException is thrown when the caller's timeout cancels the token.
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                break;

            case FakeCards.Declined:
                return ChargeResult.Declined("card_declined", "Kart banka tarafından reddedildi.");

            case FakeCards.InsufficientFunds:
                return ChargeResult.Declined("insufficient_funds", "Kart bakiyesi yetersiz.");

            case FakeCards.Slow:
                await Task.Delay(options.Value.SlowCardDelayMilliseconds, cancellationToken);
                break;
        }

        var today = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);

        if (card.ExpiryYear < today.Year || (card.ExpiryYear == today.Year && card.ExpiryMonth < today.Month))
        {
            return ChargeResult.Declined("expired_card", "Kartın son kullanma tarihi geçmiş.");
        }

        FakeCharge charge;
        bool created;

        lock (_gate)
        {
            created = !_chargesByKey.TryGetValue(request.IdempotencyKey, out charge!);

            if (created)
            {
                charge = new FakeCharge($"fake_ch_{Guid.NewGuid():N}", request.IdempotencyKey, request.Amount, request.Currency, request.Description);
                _chargesByKey.Add(request.IdempotencyKey, charge);
            }
        }

        if (created && card.Number == FakeCards.LostResponse)
        {
            // The money was taken but the response got lost on the way.
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }

        return ChargeResult.Success(charge.Reference);
    }

    public Task<RefundResult> RefundAsync(RefundRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        lock (_gate)
        {
            if (_refundsByKey.TryGetValue(request.IdempotencyKey, out var existing))
            {
                return Task.FromResult(new RefundResult(true, existing.Reference, null));
            }

            var charge = _chargesByKey.Values.FirstOrDefault(c => c.Reference == request.ChargeReference);

            if (charge is null)
            {
                return Task.FromResult(new RefundResult(false, null, "charge_not_found"));
            }

            var alreadyRefunded = _refundsByKey.Values.Where(r => r.ChargeReference == charge.Reference).Sum(r => r.Amount);

            if (request.Amount <= 0 || alreadyRefunded + request.Amount > charge.Amount)
            {
                return Task.FromResult(new RefundResult(false, null, "refund_exceeds_charge"));
            }

            var refund = new FakeRefund($"fake_re_{Guid.NewGuid():N}", request.IdempotencyKey, charge.Reference, request.Amount);
            _refundsByKey.Add(request.IdempotencyKey, refund);

            return Task.FromResult(new RefundResult(true, refund.Reference, null));
        }
    }
}

public sealed record FakeCharge(string Reference, string IdempotencyKey, decimal Amount, string Currency, string Description);

public sealed record FakeRefund(string Reference, string IdempotencyKey, string ChargeReference, decimal Amount);
