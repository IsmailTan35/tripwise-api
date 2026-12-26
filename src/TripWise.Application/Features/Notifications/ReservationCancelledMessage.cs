namespace TripWise.Application.Features.Notifications;

/// <summary>
/// The "confirmed reservation was cancelled" message written to the outbox. The refund amounts are the values computed at
/// cancellation time; they are not recomputed when the e-mail is sent (the time left to departure may have changed meanwhile).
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
    /// <summary>The <c>OutboxMessage.Type</c> value.</summary>
    public const string MessageType = "reservation.cancelled";
}
