using System.Net;
using System.Net.Http.Json;
using TripWise.Application.Common.Paging;
using TripWise.Application.Common.Security;
using TripWise.Application.Features.Buses;
using TripWise.Application.Features.Companies;
using TripWise.Application.Features.Routes;
using TripWise.Application.Features.Trips;
using TripWise.IntegrationTests.Infrastructure;

namespace TripWise.IntegrationTests.Admin;

/// <summary>Role gate and company scope: Admin sees and manages everything, CompanyAdmin only its own company.</summary>
[Collection(IntegrationTestGroup.Name)]
public sealed class AdminAuthorizationTests(TripWiseApiFactory factory) : AdminTestBase(factory)
{
    public static TheoryData<string> AdminPaths => ["/api/admin/companies", "/api/admin/buses", "/api/admin/routes", "/api/admin/trips"];

    [Theory]
    [MemberData(nameof(AdminPaths))]
    public async Task Anonymous_gets_401_and_passenger_gets_403(string path)
    {
        var anonymous = await Factory.CreateAnonymousClient().GetAsync(path, Ct);
        var passenger = await Factory.CreateClientAs(Roles.Passenger).GetAsync(path, Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, passenger.StatusCode);
    }

    [Fact]
    public async Task Admin_lists_every_company_and_company_admin_only_their_own()
    {
        var all = await Admin.GetFromJsonAsync<PagedResult<AdminCompanyDto>>("/api/admin/companies", Json, Ct);
        var own = await PoyrazAdmin.GetFromJsonAsync<PagedResult<AdminCompanyDto>>("/api/admin/companies", Json, Ct);

        Assert.Equal(3, all!.TotalCount);
        Assert.Equal("poyraz", Assert.Single(own!.Items).Slug);
    }

    [Fact]
    public async Task Company_admin_lists_are_pinned_to_their_company()
    {
        var buses = await PoyrazAdmin.GetFromJsonAsync<PagedResult<BusDto>>("/api/admin/buses?pageSize=100", Json, Ct);
        var routes = await PoyrazAdmin.GetFromJsonAsync<PagedResult<RouteDto>>("/api/admin/routes?pageSize=100", Json, Ct);
        var trips = await PoyrazAdmin.GetFromJsonAsync<PagedResult<AdminTripDto>>("/api/admin/trips?pageSize=100", Json, Ct);

        Assert.Equal(4, buses!.TotalCount);
        Assert.Equal(6, routes!.TotalCount);
        Assert.Equal(8 * TripWiseApiFactory.SeedDays, trips!.TotalCount);
        Assert.All(buses.Items, b => Assert.Equal(PoyrazId, b.CompanyId));
        Assert.All(routes.Items, r => Assert.Equal(PoyrazId, r.CompanyId));
        Assert.All(trips.Items, t => Assert.Equal(PoyrazId, t.CompanyId));
    }

    [Theory]
    [InlineData("/api/admin/buses")]
    [InlineData("/api/admin/routes")]
    [InlineData("/api/admin/trips")]
    public async Task Company_admin_asking_for_another_company_gets_403(string path)
    {
        var response = await PoyrazAdmin.GetAsync($"{path}?companyId={BozkirId}", Ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("company.forbidden", await ProblemCodeAsync(response));
    }

    [Fact]
    public async Task Admin_can_filter_lists_by_company()
    {
        var buses = await Admin.GetFromJsonAsync<PagedResult<BusDto>>($"/api/admin/buses?companyId={BozkirId}", Json, Ct);
        var all = await Admin.GetFromJsonAsync<PagedResult<BusDto>>("/api/admin/buses", Json, Ct);

        Assert.Equal(4, buses!.TotalCount);
        Assert.Equal(12, all!.TotalCount);
        Assert.All(buses.Items, b => Assert.Equal("Bozkır Ekspres", b.CompanyName));
    }

    [Fact]
    public async Task Company_admin_cannot_read_or_change_records_of_another_company()
    {
        var bozkirBus = (await Admin.GetFromJsonAsync<PagedResult<BusDto>>($"/api/admin/buses?companyId={BozkirId}", Json, Ct))!.Items[0];
        var bozkirRoute = (await Admin.GetFromJsonAsync<PagedResult<RouteDto>>($"/api/admin/routes?companyId={BozkirId}", Json, Ct))!.Items[0];
        var bozkirTrip = (await Admin.GetFromJsonAsync<PagedResult<AdminTripDto>>($"/api/admin/trips?companyId={BozkirId}", Json, Ct))!.Items[0];

        HttpResponseMessage[] responses =
        [
            await PoyrazAdmin.GetAsync($"/api/admin/companies/{BozkirId}", Ct),
            await PoyrazAdmin.PutAsJsonAsync($"/api/admin/companies/{BozkirId}", new { name = "Ele Geçirildi", isActive = true, rowVersion = new byte[8] }, Ct),
            await PoyrazAdmin.GetAsync($"/api/admin/buses/{bozkirBus.Id}", Ct),
            await PoyrazAdmin.PutAsJsonAsync($"/api/admin/buses/{bozkirBus.Id}", new { plateNumber = "06 X 1", model = "M", isActive = false, rowVersion = bozkirBus.RowVersion }, Ct),
            await PoyrazAdmin.DeleteAsync($"/api/admin/buses/{bozkirBus.Id}", Ct),
            await PoyrazAdmin.PostAsJsonAsync("/api/admin/buses", new { companyId = BozkirId, plateNumber = "06 X 2", model = "M", layout = "2+2", rows = 10 }, Ct),
            await PoyrazAdmin.GetAsync($"/api/admin/routes/{bozkirRoute.Id}", Ct),
            await PoyrazAdmin.PutAsJsonAsync($"/api/admin/routes/{bozkirRoute.Id}", new { name = "X", distanceKm = 1, isActive = false, rowVersion = bozkirRoute.RowVersion }, Ct),
            await PoyrazAdmin.DeleteAsync($"/api/admin/routes/{bozkirRoute.Id}", Ct),
            await PoyrazAdmin.GetAsync($"/api/admin/trips/{bozkirTrip.Id}", Ct),
            await PoyrazAdmin.PutAsJsonAsync($"/api/admin/trips/{bozkirTrip.Id}", new { departureAt = Departure(2, 12), basePrice = 1, rowVersion = bozkirTrip.RowVersion }, Ct),
            await PoyrazAdmin.PostAsync($"/api/admin/trips/{bozkirTrip.Id}/cancel", null, Ct),
            await PoyrazAdmin.DeleteAsync($"/api/admin/trips/{bozkirTrip.Id}", Ct),
            await PostTripAsync(PoyrazAdmin, bozkirRoute.Id, bozkirBus.Id, Departure(2, 3)),
        ];

        Assert.All(responses, response => Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode));

        // None of them changed the data.
        var busAfter = await Admin.GetFromJsonAsync<BusDto>($"/api/admin/buses/{bozkirBus.Id}", Json, Ct);
        var tripAfter = await Admin.GetFromJsonAsync<AdminTripDto>($"/api/admin/trips/{bozkirTrip.Id}", Json, Ct);
        Assert.Equal(bozkirBus.PlateNumber, busAfter!.PlateNumber);
        Assert.True(busAfter.IsActive);
        // Equivalent: compares field by field (record equality would compare the byte[] field by reference).
        // RowVersion is the same too: the row was never written.
        Assert.Equivalent(bozkirTrip, tripAfter, strict: true);
    }

    [Fact]
    public async Task Only_admin_can_create_delete_or_deactivate_companies()
    {
        var create = await PoyrazAdmin.PostAsJsonAsync("/api/admin/companies", new { name = "Yeni", slug = "yeni" }, Ct);
        var delete = await PoyrazAdmin.DeleteAsync($"/api/admin/companies/{PoyrazId}", Ct);
        var deactivate = await PoyrazAdmin.PutAsJsonAsync($"/api/admin/companies/{PoyrazId}", new { name = "Poyraz Turizm", isActive = false, rowVersion = await CompanyRowVersionAsync(PoyrazId) }, Ct);

        Assert.Equal(HttpStatusCode.Forbidden, create.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, delete.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, deactivate.StatusCode);
        Assert.Equal("company.status_admin_only", await ProblemCodeAsync(deactivate));
    }

    [Fact]
    public async Task Company_admin_can_update_contact_details_of_own_company()
    {
        var response = await PoyrazAdmin.PutAsJsonAsync(
            $"/api/admin/companies/{PoyrazId}",
            new { name = "Poyraz Turizm A.Ş.", supportEmail = "yeni@poyraz.example", supportPhone = "0850 111 22 33", isActive = true, rowVersion = await CompanyRowVersionAsync(PoyrazId) },
            Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var company = await response.Content.ReadFromJsonAsync<AdminCompanyDto>(Json, Ct);
        Assert.Equal("Poyraz Turizm A.Ş.", company!.Name);
        Assert.Equal("yeni@poyraz.example", company.SupportEmail);
        Assert.Equal("poyraz", company.Slug);
    }
}
