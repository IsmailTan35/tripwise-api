using Microsoft.Extensions.DependencyInjection;
using TripWise.Application.Common.Time;
using TripWise.Application.Features.Trips;
using TripWise.Infrastructure.Persistence;
using TripWise.IntegrationTests.Infrastructure;
using TripWise.IntegrationTests.Persistence;

namespace TripWise.IntegrationTests.Trips;

/// <summary>
/// ROADMAP'in seed garantisi: İzmir→Ankara hattında 30 günün her günü akşam seferi ve 500 TL altı en az bir
/// seçenek vardır. Değerlendirme setinin ilk örneği ("Cuma akşamı İzmir'den Ankara'ya 500 TL altı, cam kenarı")
/// buna dayanır. Test, asistanın <c>search_trips</c> aracının çağıracağı servisin kendisini kullanır.
/// </summary>
[Collection(IntegrationTestGroup.Name)]
public sealed class SeedGuaranteeTests(TripWiseApiFactory factory)
{
    private const int Days = 30;

    // 12:00 Türkiye: bugünün akşam seferleri henüz kalkmamıştır.
    private static readonly DateTimeOffset Now = new(2026, 12, 26, 9, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Every_day_of_the_sales_horizon_has_an_izmir_ankara_evening_trip_under_500_tl_with_window_seats()
    {
        // Üretimdeki ayarla aynı: boş veritabanı + 30 günlük seed (testlerin ortak veritabanı yalnızca 3 gün içerir).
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

            // Değerlendirme setindeki araç çağrısının aynısı: akşam, en çok 500 TL.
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

        // Ufkun bittiği gün (31. gün) için sefer dönmez.
        var beyond = await search.SearchAsync(
            new TripSearchQuery { Origin = "İzmir", Destination = "Ankara", Date = today.AddDays(Days) },
            Ct);
        Assert.Empty(beyond.Items);
    }
}
