using TripWise.Domain.Common;
using TripWise.Domain.Companies;

namespace TripWise.Domain.Trips;

/// <summary>
/// Bir seferdeki tek koltuğun durumu. Eşzamanlı satışa karşı son savunma hattı
/// <see cref="RowVersion"/> sütunudur: iki işlem aynı satırı güncellerse ikincisi
/// <c>DbUpdateConcurrencyException</c> alır (iyimser eşzamanlılık).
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

    /// <summary>Koltuğu geçici olarak tutan kullanıcı (yalnızca Held durumunda dolu).</summary>
    public Guid? HeldByUserId { get; private set; }

    public DateTime? HeldUntil { get; private set; }

    /// <summary>
    /// SQL Server'ın her güncellemede kendiliğinden değiştirdiği sürüm damgası (rowversion).
    /// Uygulama bu değeri yazmaz, yalnızca okur.
    /// </summary>
    public byte[] RowVersion { get; private set; } = [];

    /// <summary>Satılmamış koltuğun fiyatını değiştirir (sefer fiyatı güncellenince).</summary>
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

    /// <summary>Koltuk şu an alınabilir mi? Süresi dolmuş tutma, boş sayılır.</summary>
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

    /// <summary>Tutulan koltuğu, tutan kullanıcı adına satılmış yapar.</summary>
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

    /// <summary>Tutmayı ya da satışı geri alır (süre dolması, iptal, iade).</summary>
    public void Release()
    {
        Status = TripSeatStatus.Available;
        HeldByUserId = null;
        HeldUntil = null;
    }
}
