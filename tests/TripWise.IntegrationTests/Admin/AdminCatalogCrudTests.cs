using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using TripWise.Application.Common.Paging;
using TripWise.Application.Features.Buses;
using TripWise.Application.Features.Companies;
using TripWise.Application.Features.Routes;
using TripWise.IntegrationTests.Infrastructure;

namespace TripWise.IntegrationTests.Admin;

/// <summary>Company, bus and route CRUD: validation, uniqueness, seat generation, deletion rules.</summary>
[Collection(IntegrationTestGroup.Name)]
public sealed class AdminCatalogCrudTests(TripWiseApiFactory factory) : AdminTestBase(factory)
{
    private static readonly string[] UnknownAmenityCodes = ["wifi", "jakuzi"];
    private static readonly string[] ReplacementAmenityCodes = ["usb", "screen"];

    [Fact]
    public async Task Company_lifecycle_create_update_deactivate_delete()
    {
        var created = await Admin.PostAsJsonAsync(
            "/api/admin/companies",
            new { name = "Toros Seyahat", slug = "toros", supportEmail = "destek@toros.example" },
            Ct);

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        var company = (await created.Content.ReadFromJsonAsync<AdminCompanyDto>(Json, Ct))!;
        Assert.EndsWith($"/api/admin/companies/{company.Id}", created.Headers.Location!.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.True(company.IsActive);

        // Visible in the public list; disappears once deactivated.
        Assert.Contains((await PublicCompaniesAsync()).Items, c => c.Slug == "toros");

        var updated = await Admin.PutAsJsonAsync($"/api/admin/companies/{company.Id}", new { name = "Toros Turizm", isActive = false, rowVersion = company.RowVersion }, Ct);
        var after = (await updated.Content.ReadFromJsonAsync<AdminCompanyDto>(Json, Ct))!;

        Assert.Equal("Toros Turizm", after.Name);
        Assert.False(after.IsActive);
        Assert.Null(after.SupportEmail);
        Assert.DoesNotContain((await PublicCompaniesAsync()).Items, c => c.Slug == "toros");

        Assert.Equal(HttpStatusCode.NoContent, (await Admin.DeleteAsync($"/api/admin/companies/{company.Id}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Admin.GetAsync($"/api/admin/companies/{company.Id}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Admin.DeleteAsync($"/api/admin/companies/{company.Id}", Ct)).StatusCode);
    }

    [Fact]
    public async Task Company_slug_must_be_unique_and_well_formed()
    {
        var duplicate = await Admin.PostAsJsonAsync("/api/admin/companies", new { name = "Başka Poyraz", slug = "poyraz" }, Ct);
        var malformed = await Admin.PostAsJsonAsync("/api/admin/companies", new { name = "Kötü", slug = "Kötü Slug" }, Ct);

        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Equal("company.slug_taken", await ProblemCodeAsync(duplicate));
        Assert.Equal(HttpStatusCode.BadRequest, malformed.StatusCode);
        Assert.True((await malformed.ReadProblemAsync()).GetProperty("errors").TryGetProperty("slug", out _));
    }

    [Fact]
    public async Task Company_in_use_cannot_be_deleted()
    {
        var response = await Admin.DeleteAsync($"/api/admin/companies/{PoyrazId}", Ct);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("company.in_use", await ProblemCodeAsync(response));
    }

    [Theory]
    [InlineData("2+1", 10, 30, 10, 20)]
    [InlineData("2+2", 11, 44, 0, 22)]
    public async Task Creating_a_bus_generates_its_seats_from_the_layout(string layout, int rows, int seats, int singles, int windows)
    {
        var bus = await CreateBusAsync(PoyrazAdmin, PoyrazId, "34 pyz 900", layout, rows, ["usb", "WIFI", "snack"]);

        Assert.Equal("34 PYZ 900", bus.PlateNumber);
        Assert.Equal(layout, bus.Layout);
        Assert.Equal(seats, bus.SeatCount);
        Assert.Equal("Poyraz Turizm", bus.CompanyName);
        Assert.Equal(["snack", "usb", "wifi"], bus.Amenities);

        var stored = await QueryDbAsync(db => db.Seats.AsNoTracking().Where(s => s.BusId == bus.Id).OrderBy(s => s.Number).ToListAsync(Ct));

        Assert.Equal(Enumerable.Range(1, seats), stored.Select(s => s.Number));
        Assert.Equal(singles, stored.Count(s => s.IsSingle));
        Assert.Equal(windows, stored.Count(s => s.IsWindow));
        Assert.Equal(rows, stored.Max(s => s.Row));
    }

    [Fact]
    public async Task Bus_create_rejects_duplicate_plate_unknown_amenity_and_bad_layout()
    {
        var duplicate = await Admin.PostAsJsonAsync("/api/admin/buses", new { companyId = PoyrazId, plateNumber = "34 pyz 101", model = "M", layout = "2+1", rows = 10 }, Ct);
        var unknownAmenity = await Admin.PostAsJsonAsync("/api/admin/buses", new { companyId = PoyrazId, plateNumber = "34 PYZ 901", model = "M", layout = "2+1", rows = 10, amenityCodes = UnknownAmenityCodes }, Ct);
        var badLayout = await Admin.PostAsJsonAsync("/api/admin/buses", new { companyId = PoyrazId, plateNumber = "34 PYZ 902", model = "M", layout = "1+1", rows = 10 }, Ct);
        var unknownCompany = await Admin.PostAsJsonAsync("/api/admin/buses", new { companyId = Guid.NewGuid(), plateNumber = "34 PYZ 903", model = "M", layout = "2+1", rows = 10 }, Ct);

        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Equal("bus.plate_taken", await ProblemCodeAsync(duplicate));

        Assert.Equal(HttpStatusCode.BadRequest, unknownAmenity.StatusCode);
        Assert.Contains("jakuzi", (await unknownAmenity.ReadProblemAsync()).GetProperty("errors").GetProperty("amenityCodes")[0].GetString());

        Assert.Equal(HttpStatusCode.BadRequest, badLayout.StatusCode);
        Assert.True((await badLayout.ReadProblemAsync()).GetProperty("errors").TryGetProperty("layout", out _));

        Assert.Equal(HttpStatusCode.NotFound, unknownCompany.StatusCode);
    }

    [Fact]
    public async Task Bus_update_replaces_details_and_amenities()
    {
        var bus = await CreateBusAsync(PoyrazAdmin, PoyrazId, "34 PYZ 910", amenities: ["wifi", "usb"]);

        var response = await PoyrazAdmin.PutAsJsonAsync(
            $"/api/admin/buses/{bus.Id}",
            new { plateNumber = "34 PYZ 911", model = "Yeni Model", amenityCodes = ReplacementAmenityCodes, isActive = false, rowVersion = bus.RowVersion },
            Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var updated = (await response.Content.ReadFromJsonAsync<BusDto>(Json, Ct))!;
        Assert.Equal("34 PYZ 911", updated.PlateNumber);
        Assert.Equal("Yeni Model", updated.Model);
        Assert.Equal(["screen", "usb"], updated.Amenities);
        Assert.False(updated.IsActive);
        Assert.Equal(bus.SeatCount, updated.SeatCount);

        // Cannot switch to another bus's plate number.
        var taken = await PoyrazAdmin.PutAsJsonAsync($"/api/admin/buses/{bus.Id}", new { plateNumber = "34 PYZ 101", model = "M", isActive = true, rowVersion = updated.RowVersion }, Ct);
        Assert.Equal(HttpStatusCode.Conflict, taken.StatusCode);
    }

    [Fact]
    public async Task Bus_without_trips_is_deleted_with_its_seats_but_bus_with_trips_is_not()
    {
        var bus = await CreateBusAsync(Admin, PoyrazId, "34 PYZ 920");
        var seeded = (await Admin.GetFromJsonAsync<PagedResult<BusDto>>("/api/admin/buses?search=34 PYZ 101", Json, Ct))!.Items[0];

        var deleted = await Admin.DeleteAsync($"/api/admin/buses/{bus.Id}", Ct);
        var inUse = await Admin.DeleteAsync($"/api/admin/buses/{seeded.Id}", Ct);

        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Equal(0, await QueryDbAsync(db => db.Seats.CountAsync(s => s.BusId == bus.Id, Ct)));
        Assert.Equal(HttpStatusCode.Conflict, inUse.StatusCode);
        Assert.Equal("bus.in_use", await ProblemCodeAsync(inUse));
    }

    [Fact]
    public async Task Creating_a_route_derives_origin_destination_duration_and_default_name()
    {
        var detail = await CreateRouteAsync(PoyrazAdmin, PoyrazId, "ada-brs");

        Assert.Equal("ADA-BRS", detail.Route.Code);
        Assert.Equal("Adana - Bursa", detail.Route.Name);
        Assert.Equal("Adana", detail.Route.OriginCity);
        Assert.Equal("Bursa", detail.Route.DestinationCity);
        Assert.Equal(600, detail.Route.DurationMinutes);
        Assert.Equal(850, detail.Route.DistanceKm);
        Assert.Equal(["Adana", "Konya", "Bursa"], detail.Stops.Select(s => s.City));
        Assert.Equal([0, 180, 600], detail.Stops.Select(s => s.MinutesFromStart));

        var fetched = await PoyrazAdmin.GetFromJsonAsync<RouteDetailDto>($"/api/admin/routes/{detail.Route.Id}", Json, Ct);
        // Equivalent compares field by field; record equality would compare the byte[] RowVersion field by reference.
        Assert.Equivalent(detail.Route, fetched!.Route, strict: true);
        Assert.Equal(detail.Stops, fetched.Stops);
    }

    [Fact]
    public async Task Route_code_is_unique_per_company_and_stations_must_exist()
    {
        await CreateRouteAsync(Admin, PoyrazId, "ADA-BRS");
        var adana = await StationIdAsync("Adana");

        var duplicate = await Admin.PostAsJsonAsync(
            "/api/admin/routes",
            new { companyId = PoyrazId, code = "ADA-BRS", distanceKm = 10, stops = new[] { new { stationId = adana, minutesFromStart = 0 }, new { stationId = await StationIdAsync("Bursa"), minutesFromStart = 60 } } },
            Ct);
        var unknownStation = await Admin.PostAsJsonAsync(
            "/api/admin/routes",
            new { companyId = PoyrazId, code = "ADA-XXX", distanceKm = 10, stops = new[] { new { stationId = adana, minutesFromStart = 0 }, new { stationId = Guid.NewGuid(), minutesFromStart = 60 } } },
            Ct);
        var singleStop = await Admin.PostAsJsonAsync(
            "/api/admin/routes",
            new { companyId = PoyrazId, code = "ADA-YYY", distanceKm = 10, stops = new[] { new { stationId = adana, minutesFromStart = 0 } } },
            Ct);

        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Equal("route.code_taken", await ProblemCodeAsync(duplicate));
        Assert.Equal(HttpStatusCode.BadRequest, unknownStation.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, singleStop.StatusCode);
        Assert.True((await singleStop.ReadProblemAsync()).GetProperty("errors").TryGetProperty("stops", out _));

        // The same code can be used in another company.
        await CreateRouteAsync(Admin, BozkirId, "ADA-BRS");
    }

    [Fact]
    public async Task Route_update_and_delete_rules()
    {
        var route = (await CreateRouteAsync(PoyrazAdmin, PoyrazId)).Route;
        var seeded = (await Admin.GetFromJsonAsync<PagedResult<RouteDto>>($"/api/admin/routes?companyId={PoyrazId}&search=IZM-ANK", Json, Ct))!.Items[0];

        var updated = await PoyrazAdmin.PutAsJsonAsync($"/api/admin/routes/{route.Id}", new { name = "Adana - Bursa Ekspres", distanceKm = 870, isActive = false, rowVersion = route.RowVersion }, Ct);
        var after = (await updated.Content.ReadFromJsonAsync<RouteDetailDto>(Json, Ct))!;

        Assert.Equal("Adana - Bursa Ekspres", after.Route.Name);
        Assert.Equal(870, after.Route.DistanceKm);
        Assert.False(after.Route.IsActive);
        Assert.Equal(3, after.Stops.Count);

        Assert.Equal(HttpStatusCode.NoContent, (await PoyrazAdmin.DeleteAsync($"/api/admin/routes/{route.Id}", Ct)).StatusCode);
        Assert.Equal(0, await QueryDbAsync(db => db.RouteStops.CountAsync(s => s.RouteId == route.Id, Ct)));

        var inUse = await Admin.DeleteAsync($"/api/admin/routes/{seeded.Id}", Ct);
        Assert.Equal(HttpStatusCode.Conflict, inUse.StatusCode);
        Assert.Equal("route.in_use", await ProblemCodeAsync(inUse));
    }

    private async Task<PagedResult<CompanyDto>> PublicCompaniesAsync() =>
        (await Factory.CreateAnonymousClient().GetFromJsonAsync<PagedResult<CompanyDto>>("/api/companies", Ct))!;
}
