using System.Net;
using System.Net.Http.Json;
using TripWise.Application.Common.Paging;
using TripWise.Application.Features.Buses;
using TripWise.Application.Features.Companies;
using TripWise.Application.Features.Routes;
using TripWise.Application.Features.Trips;
using TripWise.IntegrationTests.Infrastructure;

namespace TripWise.IntegrationTests.Admin;

/// <summary>
/// Optimistic concurrency (RowVersion): two admins read the same record and both update it. The first wins; the second
/// gets 409 because it sends the old version, and the first one's change is not overwritten (no "lost update").
/// </summary>
[Collection(IntegrationTestGroup.Name)]
public sealed class AdminConcurrencyTests(TripWiseApiFactory factory) : AdminTestBase(factory)
{
    private static readonly string[] FirstAmenities = ["wifi", "usb"];
    private static readonly string[] SecondAmenities = ["screen"];

    [Fact]
    public async Task Company_second_update_with_stale_row_version_returns_409()
    {
        var url = $"/api/admin/companies/{PoyrazId}";

        // Two clients read the same version.
        var readByFirst = (await Admin.GetFromJsonAsync<AdminCompanyDto>(url, Json, Ct))!;
        var readBySecond = (await PoyrazAdmin.GetFromJsonAsync<AdminCompanyDto>(url, Json, Ct))!;
        Assert.Equal(readByFirst.RowVersion, readBySecond.RowVersion);

        var first = await Admin.PutAsJsonAsync(url, new { name = "Poyraz Birinci", isActive = true, rowVersion = readByFirst.RowVersion }, Ct);
        var second = await PoyrazAdmin.PutAsJsonAsync(url, new { name = "Poyraz İkinci", isActive = true, rowVersion = readBySecond.RowVersion }, Ct);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        await AssertConflictAsync(second);

        // What the first one wrote is still there; the version advanced.
        var after = (await Admin.GetFromJsonAsync<AdminCompanyDto>(url, Json, Ct))!;
        Assert.Equal("Poyraz Birinci", after.Name);
        Assert.NotEqual(readByFirst.RowVersion, after.RowVersion);

        // If the second client reads the current version and retries, it succeeds.
        var retry = await PoyrazAdmin.PutAsJsonAsync(url, new { name = "Poyraz İkinci", isActive = true, rowVersion = after.RowVersion }, Ct);
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
    }

    [Fact]
    public async Task Bus_second_update_with_stale_row_version_returns_409_even_when_only_amenities_changed()
    {
        var bus = await CreateBusAsync(PoyrazAdmin, PoyrazId, "34 PYZ 970", amenities: ["wifi"]);
        var url = $"/api/admin/buses/{bus.Id}";

        // The first update only changes the amenities (join table); the bus's version must still advance.
        var first = await Admin.PutAsJsonAsync(
            url,
            new { plateNumber = bus.PlateNumber, model = bus.Model, amenityCodes = FirstAmenities, isActive = true, rowVersion = bus.RowVersion },
            Ct);
        var second = await PoyrazAdmin.PutAsJsonAsync(
            url,
            new { plateNumber = bus.PlateNumber, model = "Başka Model", amenityCodes = SecondAmenities, isActive = true, rowVersion = bus.RowVersion },
            Ct);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        await AssertConflictAsync(second);

        var after = (await Admin.GetFromJsonAsync<BusDto>(url, Json, Ct))!;
        Assert.Equal(["usb", "wifi"], after.Amenities);
        Assert.Equal(bus.Model, after.Model);
        Assert.NotEqual(bus.RowVersion, after.RowVersion);
    }

    [Fact]
    public async Task Route_second_update_with_stale_row_version_returns_409()
    {
        var route = (await CreateRouteAsync(PoyrazAdmin, PoyrazId)).Route;
        var url = $"/api/admin/routes/{route.Id}";

        var first = await Admin.PutAsJsonAsync(url, new { name = "Birinci", distanceKm = 860, isActive = true, rowVersion = route.RowVersion }, Ct);
        var second = await PoyrazAdmin.PutAsJsonAsync(url, new { name = "İkinci", distanceKm = 870, isActive = true, rowVersion = route.RowVersion }, Ct);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        await AssertConflictAsync(second);

        var after = (await Admin.GetFromJsonAsync<RouteDetailDto>(url, Json, Ct))!.Route;
        Assert.Equal("Birinci", after.Name);
        Assert.Equal(860, after.DistanceKm);
    }

    [Fact]
    public async Task Trip_second_update_with_stale_row_version_returns_409()
    {
        var route = (await CreateRouteAsync(Admin, PoyrazId)).Route;
        var bus = await CreateBusAsync(Admin, PoyrazId, "34 PYZ 971");
        var trip = await CreateTripAsync(Admin, route.Id, bus.Id, Departure(2, 9), basePrice: 400);
        var url = $"/api/admin/trips/{trip.Id}";

        var first = await Admin.PutAsJsonAsync(url, new { departureAt = Departure(2, 10), basePrice = 450, rowVersion = trip.RowVersion }, Ct);
        var second = await PoyrazAdmin.PutAsJsonAsync(url, new { departureAt = Departure(2, 11), basePrice = 300, rowVersion = trip.RowVersion }, Ct);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        await AssertConflictAsync(second);

        var after = (await Admin.GetFromJsonAsync<AdminTripDto>(url, Json, Ct))!;
        Assert.Equal(Departure(2, 10), after.DepartureAt);
        Assert.Equal(450, after.BasePrice);

        // Cancelling also changes the row: an update with the version read before the cancel cannot go through, but here
        // a more meaningful error is returned because the trip is no longer editable.
        (await Admin.PostAsync($"{url}/cancel", null, Ct)).EnsureSuccessStatusCode();
        var cancelled = (await Admin.GetFromJsonAsync<AdminTripDto>(url, Json, Ct))!;
        Assert.NotEqual(after.RowVersion, cancelled.RowVersion);
    }

    [Fact]
    public async Task Update_without_or_with_malformed_row_version_returns_400()
    {
        var bus = (await Admin.GetFromJsonAsync<PagedResult<BusDto>>($"/api/admin/buses?companyId={PoyrazId}", Json, Ct))!.Items[0];
        var route = (await Admin.GetFromJsonAsync<PagedResult<RouteDto>>($"/api/admin/routes?companyId={PoyrazId}", Json, Ct))!.Items[0];
        var trip = (await Admin.GetFromJsonAsync<PagedResult<AdminTripDto>>($"/api/admin/trips?companyId={PoyrazId}", Json, Ct))!.Items[0];

        HttpResponseMessage[] missing =
        [
            await Admin.PutAsJsonAsync($"/api/admin/companies/{PoyrazId}", new { name = "Poyraz Turizm", isActive = true }, Ct),
            await Admin.PutAsJsonAsync($"/api/admin/buses/{bus.Id}", new { plateNumber = bus.PlateNumber, model = bus.Model, isActive = true }, Ct),
            await Admin.PutAsJsonAsync($"/api/admin/routes/{route.Id}", new { name = route.Name, distanceKm = route.DistanceKm, isActive = true }, Ct),
            await Admin.PutAsJsonAsync($"/api/admin/trips/{trip.Id}", new { departureAt = Departure(2, 9), basePrice = 400 }, Ct),
        ];

        foreach (var response in missing)
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.True((await response.ReadProblemAsync()).GetProperty("errors").TryGetProperty("rowVersion", out _));
        }

        // A value of the wrong length (not 8 bytes) or not base64 is also 400; not 409 or 500.
        var wrongLength = await Admin.PutAsJsonAsync($"/api/admin/companies/{PoyrazId}", new { name = "Poyraz Turizm", isActive = true, rowVersion = new byte[3] }, Ct);
        var notBase64 = await Admin.PutAsJsonAsync($"/api/admin/companies/{PoyrazId}", new { name = "Poyraz Turizm", isActive = true, rowVersion = "base64-degil!" }, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, wrongLength.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, notBase64.StatusCode);

        // None of them changed the data.
        Assert.Equal(bus.RowVersion, (await Admin.GetFromJsonAsync<BusDto>($"/api/admin/buses/{bus.Id}", Json, Ct))!.RowVersion);
    }

    private static async Task AssertConflictAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        var problem = await response.ReadProblemAsync();
        Assert.Equal("concurrency.conflict", problem.GetProperty("code").GetString());
        Assert.Equal(409, problem.GetProperty("status").GetInt32());
    }
}
