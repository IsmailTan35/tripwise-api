namespace TripWise.Application.Features.Notifications;

/// <summary>
/// Outbox'a yazılan "kesinleşmiş rezervasyon iptal edildi" mesajı. İade tutarları iptal anında hesaplanan
/// değerlerdir; e-posta gönderilirken yeniden hesaplanmaz (kalkışa kalan süre o arada değişmiş olabilir).
/// </summary>
public sealed record ReservationCancelledMessage(
    Guid ReservationId,
    string Pnr,
    Guid UserId,
    string? ContactEmail,
    decimal PaidAmount,
    decimal DeductionPercent,
    decimal DeductionAmount,
    decimal RefundAmount,
    string Currency,
    DateTime CancelledAt)
{
    /// <summary><c>OutboxMessage.Type</c> değeri.</summary>
    public const string MessageType = "reservation.cancelled";
}
