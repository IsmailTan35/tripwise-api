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
/// Common base of the admin tests. Because they modify data, the database is reset before each test.
/// New records are created on the Adana→Bursa line, which has no route in the seed; that way they do not mix with
/// the search results that rely on the seed.
/// </summary>
public abstract class AdminTestBase(TripWiseApiFactory factory) : IAsyncLifetime
{
    protected static readonly System.Text.Json.JsonSerializerOptions Json = CatalogTestSupport.Json;

    protected TripWiseApiFactory Factory { get; } = factory;

    protected static CancellationToken Ct => TestContext.Current.CancellationToken;

    protected Guid PoyrazId { get; private set; }

    protected Guid BozkirId { get; private set; }

    protected HttpClient Admin { get; private set; } = null!;

    /// <summary>Company admin of Poyraz Turizm.</summary>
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

    /// <summary>Departure instant: <paramref name="daysFromToday"/> days from today, at the given hour in Türkiye time.</summary>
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

    /// <summary>Adana → Konya (180 min) → Bursa (600 min) route.</summary>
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

    /// <summary>The company's current concurrency stamp (sent back in the update body).</summary>
    protected async Task<byte[]> CompanyRowVersionAsync(Guid companyId) =>
        (await Admin.GetFromJsonAsync<AdminCompanyDto>($"/api/admin/companies/{companyId}", Json, Ct))!.RowVersion;

    protected static async Task<string?> ProblemCodeAsync(HttpResponseMessage response) =>
        (await response.ReadProblemAsync()).GetProperty("code").GetString();

    /// <summary>Marks the seat with the given number on a trip as sold or held directly in the database.</summary>
    protected async Task SetSeatStatusAsync(Guid tripId, int seatNumber, TripSeatStatus status, DateTime? heldUntil = null)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TripWiseDbContext>();
        Guid? holder = status == TripSeatStatus.Available ? null : await Factory.GetSeedUserIdAsync(SeedUsers.PassengerEmail);

        // ExecuteUpdateAsync: runs a single UPDATE without loading the row into memory (fields with a private set can be written too).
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
