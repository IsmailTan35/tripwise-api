using TripWise.Domain.Common;
using TripWise.Domain.Trips;

namespace TripWise.Domain.Reservations;

/// <summary>A single ticket in the reservation: a trip seat and the passenger who will sit in it.</summary>
public sealed class ReservationItem : Entity
{
    private ReservationItem()
    {
    }

    internal ReservationItem(Guid reservationId, Guid tripSeatId, decimal price, Guid? passengerId)
    {
        ReservationId = reservationId;
        TripSeatId = tripSeatId;
        PassengerId = passengerId;
        Price = Money.Round(price);
    }

    public Guid ReservationId { get; private set; }

    public Guid TripSeatId { get; private set; }

    public TripSeat? TripSeat { get; private set; }

    /// <summary>
    /// May be empty in a draft (the assistant reserves the seat without passenger details); must be set before submitting for payment.
    /// </summary>
    public Guid? PassengerId { get; private set; }

    public Passenger? Passenger { get; private set; }

    public decimal Price { get; private set; }

    /// <summary>Assigned when the reservation is confirmed; empty until then.</summary>
    public string? TicketNumber { get; private set; }

    internal void AssignPassenger(Guid passengerId) => PassengerId = Guard.NotEmpty(passengerId, nameof(passengerId));

    internal void AssignTicketNumber(string ticketNumber) => TicketNumber = ticketNumber;
}
