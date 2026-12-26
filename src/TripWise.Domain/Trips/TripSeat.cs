using TripWise.Domain.Common;
using TripWise.Domain.Companies;

namespace TripWise.Domain.Trips;

/// <summary>
/// The state of a single seat on a trip. The last line of defence against concurrent sales is
/// the <see cref="RowVersion"/> column: if two operations update the same row, the second one
/// gets <c>DbUpdateConcurrencyException</c> (optimistic concurrency).
/// </summary>
public sealed class TripSeat : Entity
{
    private TripSeat()
    {
    }

    internal TripSeat(Guid tripId, Guid seatId, decimal price)
    {
        TripId = tripId;
        SeatId = seatId;
        Price = Money.Round(price);
    }

    public Guid TripId { get; private set; }

    public Guid SeatId { get; private set; }

    public Seat? Seat { get; private set; }

    public TripSeatStatus Status { get; private set; } = TripSeatStatus.Available;

    public decimal Price { get; private set; }

    /// <summary>The user temporarily holding the seat (set only in the Held state).</summary>
    public Guid? HeldByUserId { get; private set; }

    public DateTime? HeldUntil { get; private set; }

    /// <summary>
    /// The version stamp (rowversion) that SQL Server changes automatically on every update.
    /// The application does not write this value, it only reads it.
    /// </summary>
    public byte[] RowVersion { get; private set; } = [];

    /// <summary>Changes the price of an unsold seat (when the trip price is updated).</summary>
    internal void ChangePrice(decimal price)
    {
        if (Status == TripSeatStatus.Sold)
        {
            throw new DomainException("seat_already_sold", "Satılmış koltuğun fiyatı değiştirilemez.");
        }

        if (price <= 0)
        {
            throw new DomainException("seat_price_invalid", "Koltuk fiyatı pozitif olmalıdır.");
        }

        Price = Money.Round(price);
    }

    /// <summary>Can the seat be taken right now? An expired hold counts as free.</summary>
    public bool IsAvailableAt(DateTime utcNow) =>
        Status == TripSeatStatus.Available || (Status == TripSeatStatus.Held && HeldUntil <= utcNow);

    public void Hold(Guid userId, DateTime heldUntil, DateTime utcNow)
    {
        Guard.NotEmpty(userId, nameof(userId));
        Guard.Utc(heldUntil, nameof(heldUntil));

        if (heldUntil <= utcNow)
        {
            throw new DomainException("hold_in_past", "Tutma süresi gelecekte bitmelidir.");
        }

        if (!IsAvailableAt(utcNow))
        {
            throw new DomainException("seat_not_available", "Koltuk uygun değil.");
        }

        Status = TripSeatStatus.Held;
        HeldByUserId = userId;
        HeldUntil = heldUntil;
    }

    /// <summary>Marks a held seat as sold on behalf of the user holding it.</summary>
    public void Sell(Guid userId, DateTime utcNow)
    {
        if (Status != TripSeatStatus.Held || HeldByUserId != userId)
        {
            throw new DomainException("seat_not_held_by_user", "Koltuk bu kullanıcı tarafından tutulmuyor.");
        }

        if (HeldUntil <= utcNow)
        {
            throw new DomainException("hold_expired", "Koltuğu tutma süresi dolmuş.");
        }

        Status = TripSeatStatus.Sold;
        HeldUntil = null;
    }

    /// <summary>Reverts the hold or the sale (expiration, cancellation, refund).</summary>
    public void Release()
    {
        Status = TripSeatStatus.Available;
        HeldByUserId = null;
        HeldUntil = null;
    }
}
