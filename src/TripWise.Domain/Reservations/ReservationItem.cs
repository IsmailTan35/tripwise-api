using TripWise.Domain.Common;
using TripWise.Domain.Trips;

namespace TripWise.Domain.Reservations;

/// <summary>Rezervasyondaki tek bilet: bir sefer koltuğu ve o koltukta oturacak yolcu.</summary>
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
    /// Taslakta boş olabilir (asistan koltuğu yolcu bilgisi olmadan ayırır); ödemeye gönderilmeden önce dolmalıdır.
    /// </summary>
    public Guid? PassengerId { get; private set; }

    public Passenger? Passenger { get; private set; }

    public decimal Price { get; private set; }

    /// <summary>Rezervasyon onaylanınca atanır; o zamana kadar boştur.</summary>
    public string? TicketNumber { get; private set; }

    internal void AssignPassenger(Guid passengerId) => PassengerId = Guard.NotEmpty(passengerId, nameof(passengerId));

    internal void AssignTicketNumber(string ticketNumber) => TicketNumber = ticketNumber;
}
