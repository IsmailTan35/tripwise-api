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
    /// 422: istek biçimce doğru, ama aynı anahtar daha önce BAŞKA bir istek için kullanılmış. 409 değil, çünkü
    /// yeniden denemek sonucu değiştirmez; istemci hatasıdır (anahtarı yeniden kullanmış) ve yeni anahtar gerekir.
    /// </summary>
    public static AppError KeyReused() => AppError.BusinessRule(
        "idempotency.key_reused",
        "Bu Idempotency-Key daha önce farklı bir istek için kullanıldı. Yeni istek için yeni anahtar üretin.");

    /// <summary>409: aynı anahtarlı (ya da aynı rezervasyon için) ilk istek hâlâ işleniyor; biraz sonra aynı anahtarla yeniden denenebilir.</summary>
    public static AppError InProgress() => AppError.Conflict(
        "payment.in_progress",
        "Bu rezervasyon için bir ödeme şu anda işleniyor. Birkaç saniye sonra aynı anahtarla yeniden deneyin.");

    public static AppError NotPayable(string reason) => AppError.Conflict("payment.reservation_not_payable", reason);

    /// <summary>402: istek doğru, kart reddedildi. Yanıt saklanır; başka kartla denemek için yeni anahtar gerekir.</summary>
    public static AppError Declined(string message) => AppError.PaymentRequired(DeclinedCode, message);

    /// <summary>
    /// 503: sonuç bilinmiyor (tahsilat yapılmış da olabilir). Yanıt saklanmaz; istemci AYNI anahtarla yeniden
    /// dener ve sağlayıcı aynı anahtar için ikinci tahsilat yapmaz.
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
