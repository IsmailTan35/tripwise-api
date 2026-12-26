using System.Net;
using System.Text.Json;
using TripWise.Application.Common.Security;
using TripWise.IntegrationTests.Infrastructure;
using TripWise.Infrastructure.Persistence.Seed;

namespace TripWise.IntegrationTests.Auth;

/// <summary>
/// Role policies and company scope. The identities are not fake: the seed users get a token from the real login
/// endpoint, so roles and the company id flow from the database into the token, and from the token into the authorization decision.
/// </summary>
[Collection(IntegrationTestGroup.Name)]
public sealed class AuthorizationTests(TripWiseApiFactory factory) : IAsyncLifetime
{
    private const string OtherCompanySlug = "ege-yildizi";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // The seed users' roles may have been changed by other test classes; reset to the initial state.
    public async ValueTask InitializeAsync() => await factory.ResetDatabaseAsync();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Role_protected_endpoint_distinguishes_401_from_403()
    {
        // 401: who you are is unknown (no token). 403: who you are is known but you lack permission.
        var anonymous = await factory.CreateAnonymousClient().GetAsync("/api/admin/users", Ct);
        var passenger = await (await factory.LoginAsSeedUserAsync(SeedUsers.PassengerEmail)).GetAsync("/api/admin/users", Ct);
        var companyAdmin = await (await factory.LoginAsSeedUserAsync(SeedUsers.CompanyAdminEmail)).GetAsync("/api/admin/users", Ct);
        var admin = await (await factory.LoginAsAdminAsync()).GetAsync("/api/admin/users", Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, passenger.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, companyAdmin.StatusCode);
        Assert.Equal(HttpStatusCode.OK, admin.StatusCode);

        await anonymous.ReadProblemAsync();
        await passenger.ReadProblemAsync();
    }

    [Fact]
    public async Task Company_admin_reaches_own_company_but_not_another_companys_resource()
    {
        var ownCompany = await factory.GetCompanyIdAsync(SeedUsers.CompanyAdminCompanySlug);
        var otherCompany = await factory.GetCompanyIdAsync(OtherCompanySlug);
        var companyAdmin = await factory.LoginAsSeedUserAsync(SeedUsers.CompanyAdminEmail);

        // Route-based policy: [Authorize(Policy = CompanyScope.PolicyName)]
        Assert.Equal(HttpStatusCode.OK, (await companyAdmin.GetAsync($"/_probe/scope/companies/{ownCompany}/buses", Ct)).StatusCode);

        var forbidden = await companyAdmin.GetAsync($"/_probe/scope/companies/{otherCompany}/buses", Ct);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        await forbidden.ReadProblemAsync();

        // Service helper: currentUser.EnsureCanManageCompany(...)
        Assert.Equal(HttpStatusCode.NoContent, (await companyAdmin.GetAsync($"/_probe/scope/resource?ownerCompanyId={ownCompany}", Ct)).StatusCode);

        var forbiddenByService = await companyAdmin.GetAsync($"/_probe/scope/resource?ownerCompanyId={otherCompany}", Ct);
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenByService.StatusCode);
        Assert.Equal("company.forbidden", (await forbiddenByService.ReadProblemAsync()).GetProperty("code").GetString());

        // Imperative check with IAuthorizationService.
        Assert.Equal(HttpStatusCode.NoContent, (await companyAdmin.GetAsync($"/_probe/scope/imperative/{ownCompany}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await companyAdmin.GetAsync($"/_probe/scope/imperative/{otherCompany}", Ct)).StatusCode);
    }

    [Fact]
    public async Task Admin_reaches_every_company_and_passenger_reaches_none()
    {
        var company = await factory.GetCompanyIdAsync(OtherCompanySlug);
        var admin = await factory.LoginAsAdminAsync();
        var passenger = await factory.LoginAsSeedUserAsync(SeedUsers.PassengerEmail);

        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync($"/_probe/scope/companies/{company}/buses", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.GetAsync($"/_probe/scope/imperative/{company}", Ct)).StatusCode);

        Assert.Equal(HttpStatusCode.Forbidden, (await passenger.GetAsync($"/_probe/scope/companies/{company}/buses", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await passenger.GetAsync($"/_probe/scope/imperative/{company}", Ct)).StatusCode);
    }

    [Fact]
    public async Task Company_scope_policy_returns_401_without_token_and_fails_closed_without_route_parameter()
    {
        var company = await factory.GetCompanyIdAsync(OtherCompanySlug);

        var anonymous = await factory.CreateAnonymousClient().GetAsync($"/_probe/scope/companies/{company}/buses", Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        // If the policy is put in the wrong place (no companyId in the route) even Admin cannot pass: it denies instead of silently allowing.
        var misuse = await (await factory.LoginAsAdminAsync()).GetAsync("/_probe/scope/no-company-in-route", Ct);
        Assert.Equal(HttpStatusCode.Forbidden, misuse.StatusCode);
    }

    [Fact]
    public async Task Company_filter_pins_company_admin_to_own_company()
    {
        var ownCompany = await factory.GetCompanyIdAsync(SeedUsers.CompanyAdminCompanySlug);
        var otherCompany = await factory.GetCompanyIdAsync(OtherCompanySlug);
        var companyAdmin = await factory.LoginAsSeedUserAsync(SeedUsers.CompanyAdminEmail);
        var admin = await factory.LoginAsAdminAsync();

        // CompanyAdmin is pinned to its own company even without passing a filter; it cannot ask for another company.
        var pinned = await (await companyAdmin.GetAsync("/_probe/scope/report", Ct)).ReadJsonAsync();
        Assert.Equal(ownCompany, pinned.GetProperty("companyId").GetGuid());
        Assert.Equal(HttpStatusCode.Forbidden, (await companyAdmin.GetAsync($"/_probe/scope/report?companyId={otherCompany}", Ct)).StatusCode);

        // Admin: all companies (null) when there is no filter, that company when one is given.
        var all = await (await admin.GetAsync("/_probe/scope/report", Ct)).ReadJsonAsync();
        Assert.Equal(JsonValueKind.Null, all.GetProperty("companyId").ValueKind);

        var one = await (await admin.GetAsync($"/_probe/scope/report?companyId={otherCompany}", Ct)).ReadJsonAsync();
        Assert.Equal(otherCompany, one.GetProperty("companyId").GetGuid());

        var passenger = await factory.LoginAsSeedUserAsync(SeedUsers.PassengerEmail);
        Assert.Equal(HttpStatusCode.Forbidden, (await passenger.GetAsync("/_probe/scope/report", Ct)).StatusCode);
    }
}
