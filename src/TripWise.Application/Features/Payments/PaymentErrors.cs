using TripWise.Application.Common.Results;

namespace TripWise.Application.Features.Payments;

public static class PaymentErrors
{
    public const string IdempotencyHeader = "Idempotency-Key";
    public const int MaxIdempotencyKeyLength = 100;

    public const string DeclinedCode = "payment.declined";
    public const string GatewayTimeoutCode = "payment.gateway_timeout";
    public const string ReservationChangedCode = "payment.reservation_changed";

    public static AppError IdempotencyKeyInvalid(string message) =>
        AppError.Validation(new Dictionary<string, string[]> { [IdempotencyHeader] = [message] });

    /// <summary>
    /// 422: the request is well-formed, but the same key was already used for a DIFFERENT request. Not 409, because
    /// retrying does not change the outcome; it is a client error (the key was reused) and a new key is needed.
    /// </summary>
    public static AppError KeyReused() => AppError.BusinessRule(
        "idempotency.key_reused",
        "Bu Idempotency-Key daha önce farklı bir istek için kullanıldı. Yeni istek için yeni anahtar üretin.");

    /// <summary>409: the first request with the same key (or for the same reservation) is still being processed; it can be retried with the same key shortly.</summary>
    public static AppError InProgress() => AppError.Conflict(
        "payment.in_progress",
        "Bu rezervasyon için bir ödeme şu anda işleniyor. Birkaç saniye sonra aynı anahtarla yeniden deneyin.");

    public static AppError NotPayable(string reason) => AppError.Conflict("payment.reservation_not_payable", reason);

    /// <summary>402: the request is correct, the card was declined. The response is stored; trying another card needs a new key.</summary>
    public static AppError Declined(string message) => AppError.PaymentRequired(DeclinedCode, message);

    /// <summary>
    /// 503: the outcome is unknown (the charge may have gone through). The response is not stored; the client retries
    /// with the SAME key and the provider does not charge a second time for the same key.
    /// </summary>
    public static AppError GatewayTimeout() => AppError.Unavailable(
        GatewayTimeoutCode,
        "Ödeme sağlayıcısı zamanında yanıt vermedi. Aynı Idempotency-Key ile yeniden deneyin; kartınızdan iki kez çekim yapılmaz.");

    public static AppError ReservationChanged(bool refunded) => AppError.Conflict(
        ReservationChangedCode,
        refunded
            ? "Ödeme sırasında rezervasyonun süresi doldu ya da rezervasyon değişti. Tahsilat iade edildi; lütfen yeniden koltuk seçin."
            : "Ödeme sırasında rezervasyonun süresi doldu ya da rezervasyon değişti. Tahsilat için müşteri hizmetleriyle iletişime geçin.");
}
