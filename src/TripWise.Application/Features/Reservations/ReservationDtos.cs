using TripWise.Application.Features.Trips;
using TripWise.Domain.Reservations;

namespace TripWise.Application.Features.Reservations;

public sealed record ReservationPassengerDto(string FirstName, string LastName, Gender Gender);

/// <summary>A single seat in a reservation. The passenger is empty on a draft, the ticket number until payment completes.</summary>
public sealed record ReservationItemDto(
    Guid Id,
    Guid TripSeatId,
    int SeatNumber,
    bool IsWindow,
    bool IsSingle,
    decimal Price,
    ReservationPassengerDto? Passenger,
    string? TicketNumber);

/// <summary>Summary of the trip the reservation belongs to.</summary>
public sealed record ReservationTripDto(
    Guid Id,
    TripCompanyDto Company,
    TripStopDto Origin,
    TripStopDto Destination,
    DateTime DepartureAt,
    DateTime ArrivalAt);

/// <summary>A reservation. Times are in UTC.</summary>
public sealed record ReservationDto
{
    public required Guid Id { get; init; }

    public required string Pnr { get; init; }

    public required Guid UserId { get; init; }

    /// <summary>
    /// Effective status: an expired but not yet cleaned-up draft or awaiting-payment reservation returns <c>Expired</c>.
    /// </summary>
    public required ReservationStatus Status { get; init; }

    public required ReservationSource Source { get; init; }

    public required ReservationTripDto Trip { get; init; }

    public required IReadOnlyList<ReservationItemDto> Items { get; init; }

    public required decimal TotalAmount { get; init; }

    public required string Currency { get; init; }

    /// <summary>The last instant the seats are held; empty for a confirmed or closed reservation.</summary>
    public required DateTime? ExpiresAt { get; init; }

    public required DateTime CreatedAt { get; init; }

    public required DateTime? ConfirmedAt { get; init; }

    public required DateTime? CancelledAt { get; init; }

    /// <summary>Amount refunded to the card on cancellation (0 if there is no refund).</summary>
    public required decimal RefundedAmount { get; init; }

    public required string? ContactEmail { get; init; }

    public required string? ContactPhone { get; init; }
}

/// <summary>The deduction and refund that will be (or were) applied on cancellation.</summary>
/// <param name="HoursBeforeDeparture">Time left to departure (hours, rounded down).</param>
/// <param name="DeductionPercent">Deduction rate; if 100, no refund is made.</param>
public sealed record RefundQuoteDto(
    decimal PaidAmount,
    decimal DeductionPercent,
    decimal DeductionAmount,
    decimal RefundAmount,
    int HoursBeforeDeparture,
    string Currency);

public sealed record ReservationCancellationDto(ReservationDto Reservation, RefundQuoteDto? Refund);
