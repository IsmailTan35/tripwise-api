using TripWise.Infrastructure.Persistence.Seed;

namespace TripWise.UnitTests.Infrastructure;

/// <summary>Verifies without a database that the seed timetable is internally consistent.</summary>
public sealed class SeedCatalogTests
{
    private static readonly HashSet<(string Company, string Code)> RouteCodes =
        [.. SeedCatalog.Routes.SelectMany(r => new[] { r, r.Reverse() }).Select(r => (r.CompanySlug, r.Code))];

    [Fact]
    public void Every_schedule_entry_points_to_an_existing_route_and_bus_of_the_same_company()
    {
        Assert.All(SeedCatalog.Schedule, entry =>
        {
            Assert.Contains((entry.CompanySlug, entry.RouteCode), RouteCodes);
            Assert.Contains(SeedCatalog.Buses, bus => bus.Plate == entry.Plate && bus.CompanySlug == entry.CompanySlug);
        });
    }

    [Fact]
    public void No_bus_departs_twice_at_the_same_time()
    {
        var keys = SeedCatalog.Schedule.Select(entry => (entry.Plate, entry.DepartureLocal)).ToList();

        Assert.Equal(keys.Count, keys.Distinct().Count());
    }

    [Fact]
    public void Reverse_route_mirrors_stops_and_keeps_total_duration()
    {
        var route = SeedCatalog.Routes.First(r => r.Code == "IZM-ANK" && r.CompanySlug == "poyraz");

        var reverse = route.Reverse();

        Assert.Equal("ANK-IZM", reverse.Code);
        Assert.Equal([("ANK", 0), ("ESK", 150), ("IZM", 480)], reverse.Stops);
    }

    [Fact]
    public void Price_is_deterministic_for_same_trip_and_date()
    {
        var entry = SeedCatalog.Schedule[0];
        var date = new DateOnly(2026, 12, 26);

        Assert.Equal(DatabaseSeeder.PriceFor(entry, date), DatabaseSeeder.PriceFor(entry, date));
    }

    [Fact]
    public void Izmir_ankara_has_an_evening_trip_under_500_tl_every_day_of_the_year()
    {
        var eveningTrips = SeedCatalog.Schedule
            .Where(entry => entry.RouteCode == "IZM-ANK" && entry.DepartureLocal >= new TimeOnly(18, 0))
            .ToList();

        var start = new DateOnly(2026, 1, 1);

        for (var day = 0; day < 730; day++)
        {
            var date = start.AddDays(day);
            Assert.Contains(eveningTrips, entry => DatabaseSeeder.PriceFor(entry, date) < 500m);
        }
    }

    [Fact]
    public void Prices_stay_within_configured_multiplier()
    {
        var start = new DateOnly(2026, 1, 1);

        foreach (var entry in SeedCatalog.Schedule)
        {
            for (var day = 0; day < 60; day++)
            {
                var price = DatabaseSeeder.PriceFor(entry, start.AddDays(day));

                // Lower bound: -5% variation and rounding down to a multiple of 5 TL.
                Assert.InRange(price, (entry.BasePrice * 0.95m) - 5m, entry.BasePrice * SeedCatalog.MaxPriceMultiplier);
                Assert.Equal(0, price % 5);
            }
        }
    }
}
