namespace TripWise.Application.Features.Reservations;

/// <summary>
/// Reservation business rules. Their source is the <c>docs/policies/tripwise-odeme-rezervasyon.md</c> document; the code follows the document.
/// </summary>
public static class ReservationRules
{
    /// <summary>Maximum number of seats in a single reservation.</summary>
    public const int MaxSeatsPerReservation = 5;

    /// <summary>Seat hold duration. Confirmation and payment must finish within it; a failed payment does not extend it.</summary>
    public static readonly TimeSpan HoldDuration = TimeSpan.FromMinutes(10);
}
