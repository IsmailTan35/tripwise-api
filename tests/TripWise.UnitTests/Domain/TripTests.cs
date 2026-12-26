using TripWise.Domain.Common;
using TripWise.Domain.Companies;
using TripWise.Domain.Trips;

namespace TripWise.UnitTests.Domain;

public sealed class TripTests
{
    [Fact]
    public void Schedule_creates_one_trip_seat_per_bus_seat_and_prices_singles_higher()
    {
        var trip = DomainFixtures.Trip(BusLayout.TwoPlusOne, basePrice: 500, singleSeatSurcharge: 100);

        Assert.Equal(30, trip.Seats.Count);
        Assert.Equal(TripStatus.Scheduled, trip.Status);
        Assert.All(trip.Seats, seat => Assert.Equal(TripSeatStatus.Available, seat.Status));

        // 10 rows → 10 single seats at 600 TL, the remaining 20 seats at 500 TL.
        Assert.Equal(10, trip.Seats.Count(s => s.Price == 600));
        Assert.Equal(20, trip.Seats.Count(s => s.Price == 500));
    }

    [Fact]
    public void Schedule_rejects_bus_of_another_company()
    {
        var bus = Bus.Create(Guid.NewGuid(), "34 X 1", "M", BusLayout.TwoPlusTwo, 10);
        var route = DomainFixtures.Route(Guid.NewGuid());

        var exception = Assert.Throws<DomainException>(() =>
            Trip.Schedule(route, bus, DomainFixtures.Now, DomainFixtures.Now.AddHours(8), 400));

        Assert.Equal("trip_company_mismatch", exception.Code);
    }

    [Fact]
    public void Schedule_rejects_arrival_before_departure()
    {
        var companyId = Guid.NewGuid();
        var bus = Bus.Create(companyId, "34 X 1", "M", BusLayout.TwoPlusTwo, 10);

        var exception = Assert.Throws<DomainException>(() =>
            Trip.Schedule(DomainFixtures.Route(companyId), bus, DomainFixtures.Now, DomainFixtures.Now, 400));

        Assert.Equal("trip_arrival_before_departure", exception.Code);
    }

    [Fact]
    public void Schedule_rejects_non_utc_times()
    {
        var companyId = Guid.NewGuid();
        var bus = Bus.Create(companyId, "34 X 1", "M", BusLayout.TwoPlusTwo, 10);
        var local = new DateTime(2026, 12, 26, 9, 0, 0, DateTimeKind.Local);

        var exception = Assert.Throws<DomainException>(() =>
            Trip.Schedule(DomainFixtures.Route(companyId), bus, local, local.AddHours(8), 400));

        Assert.Equal("not_utc", exception.Code);
    }

    [Fact]
    public void Cancel_is_rejected_after_departure()
    {
        var trip = DomainFixtures.Trip();
        trip.MarkDeparted();

        var exception = Assert.Throws<DomainException>(trip.Cancel);

        Assert.Equal("trip_already_departed", exception.Code);
    }
}
