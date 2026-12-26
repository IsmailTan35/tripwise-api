namespace TripWise.Domain.Reservations;

public enum ReservationStatus
{
    /// <summary>Draft: a reservation prepared by the assistant or the user that has not yet been submitted for payment.</summary>
    Draft = 1,
    PendingPayment = 2,
    Confirmed = 3,
    Cancelled = 4,
    Expired = 5,
}
