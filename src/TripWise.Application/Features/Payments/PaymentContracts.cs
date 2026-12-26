using TripWise.Application.Common.Results;
using TripWise.Application.Features.Reservations;
using TripWise.Domain.Payments;

namespace TripWise.Application.Features.Payments;

/// <summary><c>POST /api/reservations/{id}/payments</c> gövdesi.</summary>
public sealed record PayReservationRequest(string? CardNumber, string? CardHolderName, int ExpiryMonth, int ExpiryYear, string? Cvv);

/// <summary>Başarılı ödemenin yanıtı: ödeme ve kesinleşmiş rezervasyon (bilet numaralarıyla).</summary>
public sealed record PaymentDto(
    Guid PaymentId,
    PaymentStatus Status,
    decimal Amount,
    string Currency,
    string Provider,
    string? ProviderReference,
    DateTime? CompletedAt,
    ReservationDto Reservation);

/// <param name="Replayed">Yanıt yeni üretilmedi; aynı <c>Idempotency-Key</c> ile daha önce saklanan yanıt döndü.</param>
public sealed record PaymentOutcome(Result<PaymentDto> Result, bool Replayed);

public sealed class PaymentOptions
{
    public const string SectionName = "Payments";

    /// <summary>Sağlayıcı bu sürede yanıt vermezse istek zaman aşımına uğramış sayılır.</summary>
    public int GatewayTimeoutMilliseconds { get; init; } = 10_000;

    /// <summary>
    /// "İşlem sürüyor" görünen bir kayıt bu süreden eskiyse sahibinin öldüğü (süreç çöktü) varsayılır ve yeni istek
    /// işlemi devralır. Sağlayıcı zaman aşımından belirgin biçimde uzun olmalıdır.
    /// </summary>
    public int ProcessingTimeoutSeconds { get; init; } = 60;
}

/// <summary>Outbox'a yazılan "bilet kesildi" mesajı. E-postayı gönderen iş bu tiple okur.</summary>
public sealed record TicketIssuedMessage(
    Guid ReservationId,
    string Pnr,
    Guid UserId,
    string? ContactEmail,
    Guid PaymentId,
    decimal TotalAmount,
    string Currency,
    DateTime ConfirmedAt)
{
    /// <summary><c>OutboxMessage.Type</c> değeri.</summary>
    public const string MessageType = "ticket.issued";
}

public interface IPaymentService
{
    /// <summary>
    /// Ödeme bekleyen rezervasyonu tahsil eder ve kesinleştirir. <paramref name="idempotencyKey"/> zorunludur.
    /// Hatalar: <c>validation.failed</c> (400, anahtar yok/geçersiz), <c>payment.declined</c> (402),
    /// <c>reservation.not_found</c> (404), <c>reservation.expired</c>, <c>payment.reservation_not_payable</c>,
    /// <c>payment.in_progress</c>, <c>payment.reservation_changed</c> (409), <c>idempotency.key_reused</c> (422),
    /// <c>payment.gateway_timeout</c> (503).
    /// </summary>
    Task<PaymentOutcome> PayAsync(Guid reservationId, string? idempotencyKey, PayReservationRequest request, CancellationToken cancellationToken);
}
