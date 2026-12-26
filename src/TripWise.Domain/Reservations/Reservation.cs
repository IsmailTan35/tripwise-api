using System.Globalization;
using TripWise.Domain.Common;
using TripWise.Domain.Trips;

namespace TripWise.Domain.Reservations;

/// <summary>
/// Reservation. State transitions are made only through this class's methods:
/// Draft → PendingPayment → Confirmed; Draft/PendingPayment → Expired; Draft/PendingPayment/Confirmed → Cancelled.
/// </summary>
public sealed class Reservation : Entity
{
    private readonly List<ReservationItem> _items = [];

    private Reservation()
    {
    }

    private Reservation(Guid userId, Guid tripId, ReservationSource source, string pnr, DateTime createdAt, DateTime expiresAt)
    {
        UserId = userId;
        TripId = tripId;
        Source = source;
        Pnr = pnr;
        CreatedAt = createdAt;
        ExpiresAt = expiresAt;
    }

    public string Pnr { get; private set; } = null!;

    public Guid UserId { get; private set; }

    public Guid TripId { get; private set; }

    public Trip? Trip { get; private set; }

    public ReservationStatus Status { get; private set; } = ReservationStatus.Draft;

    public ReservationSource Source { get; private set; }

    public decimal TotalAmount { get; private set; }

    public string Currency { get; private set; } = Money.DefaultCurrency;

    public string? ContactEmail { get; private set; }

    public string? ContactPhone { get; private set; }

    /// <summary>If payment is not completed by this moment, the reservation expires and the seats are released.</summary>
    public DateTime? ExpiresAt { get; private set; }

    public DateTime CreatedAt { get; private set; }

    public DateTime? ConfirmedAt { get; private set; }

    public DateTime? CancelledAt { get; private set; }

    public string? CancellationReason { get; private set; }

    /// <summary>Optimistic concurrency stamp; see <see cref="TripSeat.RowVersion"/>.</summary>
    public byte[] RowVersion { get; private set; } = [];

    public IReadOnlyCollection<ReservationItem> Items => _items;

    public static Reservation CreateDraft(
        Guid userId,
        Guid tripId,
        ReservationSource source,
        DateTime utcNow,
        DateTime expiresAt,
        string? pnr = null)
    {
        Guard.NotEmpty(userId, nameof(userId));
        Guard.NotEmpty(tripId, nameof(tripId));
        Guard.Utc(utcNow, nameof(utcNow));
        Guard.Utc(expiresAt, nameof(expiresAt));

        if (expiresAt <= utcNow)
        {
            throw new DomainException("reservation_expiry_in_past", "Son geçerlilik zamanı gelecekte olmalıdır.");
        }

        return new Reservation(userId, tripId, source, pnr ?? PnrCode.Generate(), utcNow, expiresAt);
    }

    public ReservationItem AddItem(Guid tripSeatId, decimal price, Guid? passengerId = null)
    {
        EnsureStatus("reservation_not_editable", ReservationStatus.Draft);
        Guard.NotEmpty(tripSeatId, nameof(tripSeatId));
        Guard.NotNegative(price, nameof(price));

        if (_items.Any(i => i.TripSeatId == tripSeatId))
        {
            throw new DomainException("reservation_duplicate_seat", "Aynı koltuk rezervasyona iki kez eklenemez.");
        }

        var item = new ReservationItem(Id, tripSeatId, price, passengerId);
        _items.Add(item);
        TotalAmount = _items.Sum(i => i.Price);
        return item;
    }

    /// <summary>Assigns a passenger to a seat in the draft.</summary>
    public void AssignPassenger(Guid itemId, Guid passengerId)
    {
        EnsureStatus("reservation_not_editable", ReservationStatus.Draft);

        var item = _items.FirstOrDefault(i => i.Id == itemId)
            ?? throw new DomainException("reservation_item_not_found", "Rezervasyon kalemi bulunamadı.");

        item.AssignPassenger(passengerId);
    }

    public void SetContact(string? email, string? phone)
    {
        ContactEmail = email;
        ContactPhone = phone;
    }

    /// <summary>Submits the draft for payment (corresponds to the user's confirmation in the assistant flow).</summary>
    public void SubmitForPayment(DateTime utcNow, DateTime expiresAt)
    {
        EnsureStatus("reservation_not_draft", ReservationStatus.Draft);
        EnsureNotExpired(utcNow);

        if (_items.Count == 0)
        {
            throw new DomainException("reservation_empty", "Rezervasyonda en az bir koltuk olmalıdır.");
        }

        if (_items.Any(i => i.PassengerId is null))
        {
            throw new DomainException("reservation_missing_passenger", "Her koltuk için yolcu bilgisi girilmelidir.");
        }

        Status = ReservationStatus.PendingPayment;
        ExpiresAt = Guard.Utc(expiresAt, nameof(expiresAt));
    }

    /// <summary>Called when payment succeeds; assigns a ticket number to every item.</summary>
    public void Confirm(DateTime utcNow)
    {
        EnsureStatus("reservation_not_pending_payment", ReservationStatus.PendingPayment);
        EnsureNotExpired(utcNow);

        Status = ReservationStatus.Confirmed;
        ConfirmedAt = utcNow;
        ExpiresAt = null;

        var index = 1;
        foreach (var item in _items)
        {
            item.AssignTicketNumber(string.Create(CultureInfo.InvariantCulture, $"TW-{Pnr}-{index++:00}"));
        }
    }

    public void Cancel(DateTime utcNow, string? reason)
    {
        EnsureStatus(
            "reservation_not_cancellable",
            ReservationStatus.Draft,
            ReservationStatus.PendingPayment,
            ReservationStatus.Confirmed);

        Status = ReservationStatus.Cancelled;
        CancelledAt = utcNow;
        CancellationReason = reason;
        ExpiresAt = null;
    }

    /// <summary>Closes an expired, unpaid reservation (called by the background job).</summary>
    public void Expire(DateTime utcNow)
    {
        EnsureStatus("reservation_not_expirable", ReservationStatus.Draft, ReservationStatus.PendingPayment);

        if (ExpiresAt > utcNow)
        {
            throw new DomainException("reservation_not_yet_expired", "Rezervasyonun süresi henüz dolmadı.");
        }

        Status = ReservationStatus.Expired;
    }

    // "params" accepts a variable number of arguments (the ...rest parameter in TypeScript).
    private void EnsureStatus(string code, params ReservationStatus[] allowed)
    {
        if (!allowed.Contains(Status))
        {
            throw new DomainException(code, $"Rezervasyon {Status} durumundayken bu işlem yapılamaz.");
        }
    }

    private void EnsureNotExpired(DateTime utcNow)
    {
        if (ExpiresAt <= utcNow)
        {
            throw new DomainException("reservation_expired", "Rezervasyonun süresi dolmuş.");
        }
    }
}
