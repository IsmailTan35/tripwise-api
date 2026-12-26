using TripWise.Domain.Common;
using TripWise.Domain.Routes;

namespace TripWise.UnitTests.Domain;

public sealed class RouteTests
{
    [Fact]
    public void Create_orders_stops_and_derives_origin_destination_and_duration()
    {
        var (izmir, eskisehir, ankara) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());

        var route = Route.Create(Guid.NewGuid(), "izm-ank", "İzmir - Ankara", 590, [(izmir, 0), (eskisehir, 330), (ankara, 480)]);

        Assert.Equal("IZM-ANK", route.Code);
        Assert.Equal(izmir, route.OriginStationId);
        Assert.Equal(ankara, route.DestinationStationId);
        Assert.Equal(480, route.DurationMinutes);
        Assert.Equal([1, 2, 3], route.Stops.Select(s => s.Sequence));
    }

    [Fact]
    public void Create_requires_at_least_two_stops()
    {
        var exception = Assert.Throws<DomainException>(() => Route.Create(Guid.NewGuid(), "x", "X", 10, [(Guid.NewGuid(), 0)]));

        Assert.Equal("route_needs_two_stops", exception.Code);
    }

    [Fact]
    public void Create_rejects_non_increasing_minutes()
    {
        var exception = Assert.Throws<DomainException>(() =>
            Route.Create(Guid.NewGuid(), "x", "X", 10, [(Guid.NewGuid(), 0), (Guid.NewGuid(), 100), (Guid.NewGuid(), 100)]));

        Assert.Equal("route_stops_not_increasing", exception.Code);
    }

    [Fact]
    public void Create_rejects_same_station_twice()
    {
        var station = Guid.NewGuid();

        var exception = Assert.Throws<DomainException>(() => Route.Create(Guid.NewGuid(), "x", "X", 10, [(station, 0), (station, 60)]));

        Assert.Equal("route_duplicate_station", exception.Code);
    }
}
