using Microsoft.Extensions.DependencyInjection;
using TripWise.Application.Common.Time;
using TripWise.Application.Features.Trips;
using TripWise.Infrastructure.Persistence;
using TripWise.IntegrationTests.Infrastructure;
using TripWise.IntegrationTests.Persistence;

namespace TripWise.IntegrationTests.Trips;

/// <summary>
/// The seed guarantee: on the İzmir→Ankara line every one of the 30 days has an evening trip and at least one
/// option under 500 TL. The first example of the evaluation set ("Cuma akşamı İzmir'den Ankara'ya 500 TL altı, cam kenarı")
/// relies on this. The test uses the very service that the assistant's <c>search_trips</c> tool will call.
/// </summary>
[Collection(IntegrationTestGroup.Name)]
public sealed class SeedGuaranteeTests(TripWiseApiFactory factory)
{
    private const int Days = 30;

    // 12:00 Türkiye: today's evening trips have not departed yet.
    private static readonly DateTimeOffset Now = new(2026, 12, 26, 9, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Every_day_of_the_sales_horizon_has_an_izmir_ankara_evening_trip_under_500_tl_with_window_seats()
    {
        // Same as the production setting: empty database + 30-day seed (the tests' shared database contains only 3 days).
        await using var fresh = new FreshDatabase(factory, Days, Now);

        await using (var setup = fresh.NewScope())
        {
            await setup.ServiceProvider.GetRequiredService<DatabaseInitializer>().InitializeAsync(Ct);
        }

        await using var scope = fresh.NewScope();
        var search = scope.ServiceProvider.GetRequiredService<ITripSearchService>();
        var today = TurkeyTime.Today(fresh.Clock);
        var missing = new List<DateOnly>();

        for (var offset = 0; offset < Days; offset++)
        {
            var date = today.AddDays(offset);

            // The same as the tool call in the evaluation set: evening, at most 500 TL.
            var page = await search.SearchAsync(
                new TripSearchQuery { Origin = "İzmir", Destination = "Ankara", Date = date, TimeWindow = TimeWindow.Evening, MaxPrice = 500 },
                Ct);

            Assert.All(page.Items, trip =>
            {
                var local = TurkeyTime.ToLocal(trip.DepartureAt);
                Assert.Equal(date, DateOnly.FromDateTime(local));
                Assert.InRange(local.Hour, 18, 23);
                Assert.True(trip.Price <= 500);
            });

            if (!page.Items.Any(trip => trip.Price < 500 && trip.AvailableWindowSeats > 0))
            {
                missing.Add(date);
            }
        }

        Assert.True(missing.Count == 0, $"500 TL altı akşam İzmir→Ankara seferi olmayan günler: {string.Join(", ", missing)}");

        // No trip is returned for the day the horizon ends (day 31).
        var beyond = await search.SearchAsync(
            new TripSearchQuery { Origin = "İzmir", Destination = "Ankara", Date = today.AddDays(Days) },
            Ct);
        Assert.Empty(beyond.Items);
    }
}
