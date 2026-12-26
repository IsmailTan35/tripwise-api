using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TripWise.Application.Common.Paging;
using TripWise.Application.Common.Security;
using TripWise.Application.Common.Time;
using TripWise.Application.Features.Buses;
using TripWise.Application.Features.Companies;
using TripWise.Application.Features.Routes;
using TripWise.Application.Features.Stations;
using TripWise.Application.Features.Trips;
using TripWise.Domain.Trips;
using TripWise.Infrastructure.Persistence;
using TripWise.Infrastructure.Persistence.Seed;
using TripWise.IntegrationTests.Infrastructure;
using TripWise.IntegrationTests.Trips;

namespace TripWise.IntegrationTests.Admin;

/// <summary>
/// Yönetim testlerinin ortak tabanı. Veri değiştirdikleri için her testten önce veritabanı sıfırlanır.
/// Yeni kayıtlar seed'de güzergâhı olmayan Adana→Bursa hattında açılır; böylece seed'e dayanan arama
/// sonuçlarıyla karışmaz.
/// </summary>
public abstract class AdminTestBase(TripWiseApiFactory factory) : IAsyncLifetime
{
    protected static readonly System.Text.Json.JsonSerializerOptions Json = CatalogTestSupport.Json;

    protected TripWiseApiFactory Factory { get; } = factory;

    protected static CancellationToken Ct => TestContext.Current.CancellationToken;

    protected Guid PoyrazId { get; private set; }

    protected Guid BozkirId { get; private set; }

    protected HttpClient Admin { get; private set; } = null!;

    /// <summary>Poyraz Turizm'in firma yöneticisi.</summary>
    protected HttpClient PoyrazAdmin { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        await Factory.ResetDatabaseAsync();

        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TripWiseDbContext>();
        var companies = await db.Companies.AsNoTracking().ToDictionaryAsync(c => c.Slug, c => c.Id, Ct);

        PoyrazId = companies["poyraz"];
        BozkirId = companies["bozkir"];
        Admin = Factory.CreateClientAs(Roles.Admin);
        PoyrazAdmin = Factory.CreateClientAs(Roles.CompanyAdmin, companyId: PoyrazId);
    }

    public ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        return ValueTask.CompletedTask;
    }

    /// <summary>Kalkış anı: bugünden <paramref name="daysFromToday"/> gün sonra, Türkiye saatiyle verilen saat.</summary>
    protected static DateTime Departure(int daysFromToday, int hour, int minute = 0) =>
        TurkeyTime.ToUtc(CatalogTestSupport.Today.AddDays(daysFromToday), new TimeOnly(hour, minute));

    protected async Task<Guid> StationIdAsync(string city)
    {
        var page = await Admin.GetFromJsonAsync<PagedResult<StationDto>>($"/api/stations?city={Uri.EscapeDataString(city)}", Ct);
        return page!.Items[0].Id;
    }

    protected static async Task<BusDto> CreateBusAsync(HttpClient client, Guid companyId, string plate, string layout = "2+2", int rows = 10, string[]? amenities = null)
    {
        var response = await client.PostAsJsonAsync(
            "/api/admin/buses",
            new { companyId, plateNumber = plate, model = "Test Model", layout, rows, amenityCodes = amenities ?? ["wifi", "usb"] },
            Ct);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<BusDto>(Json, Ct))!;
    }

    /// <summary>Adana → Konya (180 dk) → Bursa (600 dk) güzergâhı.</summary>
    protected async Task<RouteDetailDto> CreateRouteAsync(HttpClient client, Guid companyId, string code = "ADA-BRS")
    {
        var response = await client.PostAsJsonAsync(
            "/api/admin/routes",
            new
            {
                companyId,
                code,
                distanceKm = 850,
                stops = new[]
                {
                    new { stationId = await StationIdAsync("Adana"), minutesFromStart = 0 },
                    new { stationId = await StationIdAsync("Konya"), minutesFromStart = 180 },
                    new { stationId = await StationIdAsync("Bursa"), minutesFromStart = 600 },
                },
            },
            Ct);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<RouteDetailDto>(Json, Ct))!;
    }

    protected static Task<HttpResponseMessage> PostTripAsync(HttpClient client, Guid routeId, Guid busId, DateTime departureAt, decimal basePrice = 400, decimal singleSeatSurcharge = 0) =>
        client.PostAsJsonAsync("/api/admin/trips", new { routeId, busId, departureAt, basePrice, singleSeatSurcharge }, Ct);

    protected static async Task<AdminTripDto> CreateTripAsync(HttpClient client, Guid routeId, Guid busId, DateTime departureAt, decimal basePrice = 400, decimal singleSeatSurcharge = 0)
    {
        var response = await PostTripAsync(client, routeId, busId, departureAt, basePrice, singleSeatSurcharge);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<AdminTripDto>(Json, Ct))!;
    }

    /// <summary>Firmanın güncel eşzamanlılık damgası (güncelleme gövdesinde geri gönderilir).</summary>
    protected async Task<byte[]> CompanyRowVersionAsync(Guid companyId) =>
        (await Admin.GetFromJsonAsync<AdminCompanyDto>($"/api/admin/companies/{companyId}", Json, Ct))!.RowVersion;

    protected static async Task<string?> ProblemCodeAsync(HttpResponseMessage response) =>
        (await response.ReadProblemAsync()).GetProperty("code").GetString();

    /// <summary>Bir seferin verilen numaralı koltuğunu doğrudan veritabanında satılmış ya da tutulmuş yapar.</summary>
    protected async Task SetSeatStatusAsync(Guid tripId, int seatNumber, TripSeatStatus status, DateTime? heldUntil = null)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TripWiseDbContext>();
        Guid? holder = status == TripSeatStatus.Available ? null : await Factory.GetSeedUserIdAsync(SeedUsers.PassengerEmail);

        // ExecuteUpdateAsync: satırı belleğe yüklemeden tek UPDATE çalıştırır (private set'li alanlar da yazılabilir).
        var updated = await db.TripSeats
            .Where(s => s.TripId == tripId && s.Seat!.Number == seatNumber)
            .ExecuteUpdateAsync(
                s => s
                    .SetProperty(x => x.Status, status)
                    .SetProperty(x => x.HeldByUserId, holder)
                    .SetProperty(x => x.HeldUntil, heldUntil),
                Ct);

        Assert.Equal(1, updated);
    }

    protected async Task<T> QueryDbAsync<T>(Func<TripWiseDbContext, Task<T>> query)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<TripWiseDbContext>());
    }
}
