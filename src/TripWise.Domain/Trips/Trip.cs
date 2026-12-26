using TripWise.Domain.Common;
using TripWise.Domain.Companies;
using TripWise.Domain.Routes;

namespace TripWise.Domain.Trips;

/// <summary>A single trip on a specific route with a specific bus.</summary>
public sealed class Trip : Entity
{
    private readonly List<TripSeat> _seats = [];

    private Trip()
    {
    }

    private Trip(Guid companyId, Guid routeId, Guid busId, DateTime departureAt, DateTime arrivalAt, decimal basePrice)
    {
        CompanyId = companyId;
        RouteId = routeId;
        BusId = busId;
        DepartureAt = departureAt;
        ArrivalAt = arrivalAt;
        BasePrice = Money.Round(basePrice);
    }

    /// <summary>Copy of the route's company id; simplifies company-scoped queries and authorization checks.</summary>
    public Guid CompanyId { get; private set; }

    public Company? Company { get; private set; }

    public Guid RouteId { get; private set; }

    public Route? Route { get; private set; }

    public Guid BusId { get; private set; }

    public Bus? Bus { get; private set; }

    public DateTime DepartureAt { get; private set; }

    public DateTime ArrivalAt { get; private set; }

    public decimal BasePrice { get; private set; }

    public TripStatus Status { get; private set; } = TripStatus.Scheduled;

    public DateTime CreatedAt { get; private set; } = DateTime.UtcNow;

    /// <summary>
    /// Optimistic concurrency stamp: SQL Server increments it itself every time the row changes. The admin screen sends
    /// the value it read back with the update; if someone else changed the row in between, the update is rejected with 409.
    /// </summary>
    public byte[] RowVersion { get; private set; } = [];

    public IReadOnlyCollection<TripSeat> Seats => _seats;

    /// <summary>
    /// Schedules the trip and creates a <see cref="TripSeat"/> for every seat of the bus.
    /// Single seats cost <paramref name="singleSeatSurcharge"/> more.
    /// </summary>
    /// <remarks><paramref name="bus"/> must be loaded together with its seats.</remarks>
    public static Trip Schedule(
        Route route,
        Bus bus,
        DateTime departureAt,
        DateTime arrivalAt,
        decimal basePrice,
        decimal singleSeatSurcharge = 0)
    {
        ArgumentNullException.ThrowIfNull(route);
        ArgumentNullException.ThrowIfNull(bus);
        Guard.Utc(departureAt, nameof(departureAt));
        Guard.Utc(arrivalAt, nameof(arrivalAt));
        Guard.NotNegative(singleSeatSurcharge, nameof(singleSeatSurcharge));

        if (route.CompanyId != bus.CompanyId)
        {
            throw new DomainException("trip_company_mismatch", "Otobüs ve güzergâh aynı firmaya ait olmalıdır.");
        }

        if (arrivalAt <= departureAt)
        {
            throw new DomainException("trip_arrival_before_departure", "Varış, kalkıştan sonra olmalıdır.");
        }

        if (basePrice <= 0)
        {
            throw new DomainException("trip_price_invalid", "Taban fiyat pozitif olmalıdır.");
        }

        if (bus.Seats.Count == 0)
        {
            throw new DomainException("trip_bus_has_no_seats", "Otobüsün koltukları yüklenmemiş ya da tanımlanmamış.");
        }

        var trip = new Trip(route.CompanyId, route.Id, bus.Id, departureAt, arrivalAt, basePrice);

        foreach (var seat in bus.Seats.OrderBy(s => s.Number))
        {
            var price = seat.IsSingle ? basePrice + singleSeatSurcharge : basePrice;
            trip._seats.Add(new TripSeat(trip.Id, seat.Id, price));
        }

        return trip;
    }

    /// <summary>Changes the departure and arrival time of a scheduled trip.</summary>
    public void Reschedule(DateTime departureAt, DateTime arrivalAt)
    {
        EnsureScheduled();
        Guard.Utc(departureAt, nameof(departureAt));
        Guard.Utc(arrivalAt, nameof(arrivalAt));

        if (arrivalAt <= departureAt)
        {
            throw new DomainException("trip_arrival_before_departure", "Varış, kalkıştan sonra olmalıdır.");
        }

        DepartureAt = departureAt;
        ArrivalAt = arrivalAt;
    }

    /// <summary>
    /// Changes the base price and applies the difference to seats not yet sold (the single-seat surcharge is preserved).
    /// The price of a sold seat stays at the amount the passenger paid.
    /// </summary>
    /// <remarks>The trip must be loaded together with its seats.</remarks>
    public void ChangeBasePrice(decimal basePrice)
    {
        EnsureScheduled();

        if (basePrice <= 0)
        {
            throw new DomainException("trip_price_invalid", "Taban fiyat pozitif olmalıdır.");
        }

        var newBasePrice = Money.Round(basePrice);
        var difference = newBasePrice - BasePrice;

        if (difference == 0)
        {
            return;
        }

        foreach (var seat in _seats.Where(s => s.Status != TripSeatStatus.Sold))
        {
            seat.ChangePrice(seat.Price + difference);
        }

        BasePrice = newBasePrice;
    }

    public void Cancel()
    {
        if (Status is TripStatus.Departed or TripStatus.Completed)
        {
            throw new DomainException("trip_already_departed", "Kalkmış sefer iptal edilemez.");
        }

        Status = TripStatus.Cancelled;
    }

    public void MarkDeparted()
    {
        if (Status != TripStatus.Scheduled)
        {
            throw new DomainException("trip_not_scheduled", "Yalnızca planlı sefer kalkmış olarak işaretlenebilir.");
        }

        Status = TripStatus.Departed;
    }

    private void EnsureScheduled()
    {
        if (Status != TripStatus.Scheduled)
        {
            throw new DomainException("trip_not_scheduled", "Yalnızca planlı sefer değiştirilebilir.");
        }
    }

    public void MarkCompleted()
    {
        if (Status != TripStatus.Departed)
        {
            throw new DomainException("trip_not_departed", "Yalnızca kalkmış sefer tamamlanabilir.");
        }

        Status = TripStatus.Completed;
    }
}
