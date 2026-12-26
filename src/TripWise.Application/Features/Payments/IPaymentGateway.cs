namespace TripWise.Application.Features.Payments;

/// <summary>Kart bilgisi. Yalnızca sağlayıcıya iletilir; saklanmaz ve günlüğe yazılmaz.</summary>
public sealed record PaymentCard(string Number, string HolderName, int ExpiryMonth, int ExpiryYear, string Cvv);

/// <param name="IdempotencyKey">
/// Sağlayıcıya iletilen anahtar: aynı anahtarla gelen ikinci tahsilat isteği yeni tahsilat yapmaz, ilkinin
/// sonucunu döner (Stripe ve iyzico gibi sağlayıcılar bunu destekler). Zaman aşımından sonra güvenle yeniden
/// denemeyi mümkün kılan budur.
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
/// Ödeme sağlayıcısı. Uygulaması Infrastructure'dadır (şimdilik sahte servis); gerçek bir sağlayıcının test
/// adaptörü aynı arayüzle eklenebilir. Zaman aşımını çağıran yönetir: <paramref name="cancellationToken"/> iptal
/// edilince uygulama <see cref="OperationCanceledException"/> fırlatır.
/// </summary>
public interface IPaymentGateway
{
    /// <summary><c>Payment.Provider</c> sütununa yazılan ad (ör. "fake").</summary>
    string Name { get; }

    Task<ChargeResult> ChargeAsync(ChargeRequest request, CancellationToken cancellationToken);

    Task<RefundResult> RefundAsync(RefundRequest request, CancellationToken cancellationToken);
}
