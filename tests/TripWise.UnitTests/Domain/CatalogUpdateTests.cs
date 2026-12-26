using TripWise.Domain.Common;
using TripWise.Domain.Companies;
using TripWise.Domain.Trips;

namespace TripWise.UnitTests.Domain;

/// <summary>Yönetim güncellemelerinin alan kuralları: otobüs, güzergâh ve sefer.</summary>
public sealed class CatalogUpdateTests
{
    [Fact]
    public void Bus_update_normalizes_plate_and_keeps_seats()
    {
        var bus = Bus.Create(Guid.NewGuid(), "35 t 1", "Eski", BusLayout.TwoPlusOne, 10);

        bus.UpdateDetails(" 35 abc 99 ", "Yeni Model");

        Assert.Equal("35 ABC 99", bus.PlateNumber);
        Assert.Equal("Yeni Model", bus.Model);
        Assert.Equal(30, bus.Seats.Count);
    }

    [Fact]
    public void Route_update_changes_name_and_distance_but_rejects_non_positive_distance()
    {
        var route = DomainFixtures.Route(Guid.NewGuid());

        route.UpdateDetails("İzmir - Ankara (otoyol)", 610);

        Assert.Equal("İzmir - Ankara (otoyol)", route.Name);
        Assert.Equal(610, route.DistanceKm);
        Assert.Equal(480, route.DurationMinutes);
        Assert.Equal("route_distance_invalid", Assert.Throws<DomainException>(() => route.UpdateDetails("x", 0)).Code);
    }

    [Fact]
    public void Reschedule_moves_departure_and_arrival()
    {
        var trip = DomainFixtures.Trip();
        var departure = DomainFixtures.Now.AddDays(3);

        trip.Reschedule(departure, departure.AddHours(8));

        Assert.Equal(departure, trip.DepartureAt);
        Assert.Equal(departure.AddHours(8), trip.ArrivalAt);
    }

    [Fact]
    public void Reschedule_rejects_arrival_before_departure_and_non_scheduled_trips()
    {
        var trip = DomainFixtures.Trip();
        var departure = DomainFixtures.Now.AddDays(3);

        Assert.Equal("trip_arrival_before_departure", Assert.Throws<DomainException>(() => trip.Reschedule(departure, departure)).Code);

        trip.Cancel();
        Assert.Equal("trip_not_scheduled", Assert.Throws<DomainException>(() => trip.Reschedule(departure, departure.AddHours(8))).Code);
    }

    [Fact]
    public void Price_change_shifts_unsold_seats_and_keeps_single_seat_surcharge()
    {
        var trip = DomainFixtures.Trip(BusLayout.TwoPlusOne, basePrice: 500, singleSeatSurcharge: 100);

        trip.ChangeBasePrice(540);

        Assert.Equal(540, trip.BasePrice);
        Assert.Equal(10, trip.Seats.Count(s => s.Price == 640));
        Assert.Equal(20, trip.Seats.Count(s => s.Price == 540));
    }

    [Fact]
    public void Price_change_does_not_touch_sold_seats()
    {
        var trip = DomainFixtures.Trip(BusLayout.TwoPlusTwo, basePrice: 500, singleSeatSurcharge: 0);
        var userId = Guid.NewGuid();
        var sold = trip.Seats.First();
        sold.Hold(userId, DomainFixtures.Now.AddMinutes(10), DomainFixtures.Now);
        sold.Sell(userId, DomainFixtures.Now);

        trip.ChangeBasePrice(450);

        Assert.Equal(500, sold.Price);
        Assert.All(trip.Seats.Where(s => s != sold), s => Assert.Equal(450, s.Price));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Price_change_rejects_non_positive_price(int price)
    {
        var trip = DomainFixtures.Trip();

        Assert.Equal("trip_price_invalid", Assert.Throws<DomainException>(() => trip.ChangeBasePrice(price)).Code);
    }

    [Fact]
    public void Price_change_is_rejected_for_cancelled_trip()
    {
        var trip = DomainFixtures.Trip();
        trip.Cancel();

        Assert.Equal("trip_not_scheduled", Assert.Throws<DomainException>(() => trip.ChangeBasePrice(600)).Code);
        Assert.Equal(TripStatus.Cancelled, trip.Status);
    }
}
