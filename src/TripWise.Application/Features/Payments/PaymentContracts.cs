using TripWise.Application.Common.Results;
using TripWise.Application.Features.Reservations;
using TripWise.Domain.Payments;

namespace TripWise.Application.Features.Payments;

/// <summary>Body of <c>POST /api/reservations/{id}/payments</c>.</summary>
public sealed record PayReservationRequest(string? CardNumber, string? CardHolderName, int ExpiryMonth, int ExpiryYear, string? Cvv);

/// <summary>Response of a successful payment: the payment and the confirmed reservation (with ticket numbers).</summary>
public sealed record PaymentDto(
    Guid PaymentId,
    PaymentStatus Status,
    decimal Amount,
    string Currency,
    string Provider,
    string? ProviderReference,
    DateTime? CompletedAt,
    ReservationDto Reservation);

/// <param name="Replayed">The response was not newly produced; the response stored earlier for the same <c>Idempotency-Key</c> was returned.</param>
public sealed record PaymentOutcome(Result<PaymentDto> Result, bool Replayed);

public sealed class PaymentOptions
{
    public const string SectionName = "Payments";

    /// <summary>If the provider does not respond within this time the request is considered timed out.</summary>
    public int GatewayTimeoutMilliseconds { get; init; } = 10_000;

    /// <summary>
    /// If a record that looks "in progress" is older than this, its owner is assumed dead (the process crashed) and the new
    /// request takes the operation over. Must be clearly longer than the provider timeout.
    /// </summary>
    public int ProcessingTimeoutSeconds { get; init; } = 60;
}

/// <summary>The "ticket issued" message written to the outbox. The job that sends the e-mail reads it with this type.</summary>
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
    /// <summary>The <c>OutboxMessage.Type</c> value.</summary>
    public const string MessageType = "ticket.issued";
}

public interface IPaymentService
{
    /// <summary>
    /// Charges and confirms a reservation that is awaiting payment. <paramref name="idempotencyKey"/> is required.
    /// Errors: <c>validation.failed</c> (400, key missing/invalid), <c>payment.declined</c> (402),
    /// <c>reservation.not_found</c> (404), <c>reservation.expired</c>, <c>payment.reservation_not_payable</c>,
    /// <c>payment.in_progress</c>, <c>payment.reservation_changed</c> (409), <c>idempotency.key_reused</c> (422),
    /// <c>payment.gateway_timeout</c> (503).
    /// </summary>
    Task<PaymentOutcome> PayAsync(Guid reservationId, string? idempotencyKey, PayReservationRequest request, CancellationToken cancellationToken);
}
