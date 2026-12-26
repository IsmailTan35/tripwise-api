using System.Net;
using System.Text.Json;
using TripWise.Application.Common.Security;
using TripWise.IntegrationTests.Infrastructure;
using TripWise.Infrastructure.Persistence.Seed;

namespace TripWise.IntegrationTests.Auth;

/// <summary>
/// Rol politikaları ve firma kapsamı. Kimlikler sahte değil: seed kullanıcıları gerçek giriş uç noktasından
/// belirteç alır, yani roller ve firma kimliği veritabanından belirtece, belirteçten yetki kararına akar.
/// </summary>
[Collection(IntegrationTestGroup.Name)]
public sealed class AuthorizationTests(TripWiseApiFactory factory) : IAsyncLifetime
{
    private const string OtherCompanySlug = "ege-yildizi";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // Seed kullanıcılarının rolleri başka test sınıflarında değişmiş olabilir; başlangıç durumuna dönülür.
    public async ValueTask InitializeAsync() => await factory.ResetDatabaseAsync();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Role_protected_endpoint_distinguishes_401_from_403()
    {
        // 401: kim olduğun bilinmiyor (belirteç yok). 403: kim olduğun belli ama yetkin yok.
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

        // Yol tabanlı politika: [Authorize(Policy = CompanyScope.PolicyName)]
        Assert.Equal(HttpStatusCode.OK, (await companyAdmin.GetAsync($"/_probe/scope/companies/{ownCompany}/buses", Ct)).StatusCode);

        var forbidden = await companyAdmin.GetAsync($"/_probe/scope/companies/{otherCompany}/buses", Ct);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        await forbidden.ReadProblemAsync();

        // Servis yardımcısı: currentUser.EnsureCanManageCompany(...)
        Assert.Equal(HttpStatusCode.NoContent, (await companyAdmin.GetAsync($"/_probe/scope/resource?ownerCompanyId={ownCompany}", Ct)).StatusCode);

        var forbiddenByService = await companyAdmin.GetAsync($"/_probe/scope/resource?ownerCompanyId={otherCompany}", Ct);
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenByService.StatusCode);
        Assert.Equal("company.forbidden", (await forbiddenByService.ReadProblemAsync()).GetProperty("code").GetString());

        // IAuthorizationService ile buyurgan denetim.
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

        // Politika yanlış yere yazılmışsa (yolda companyId yok) Admin bile geçemez: sessizce izin vermek yerine reddeder.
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

        // CompanyAdmin süzgeç vermese de kendi firmasına sabitlenir; başka firmayı isteyemez.
        var pinned = await (await companyAdmin.GetAsync("/_probe/scope/report", Ct)).ReadJsonAsync();
        Assert.Equal(ownCompany, pinned.GetProperty("companyId").GetGuid());
        Assert.Equal(HttpStatusCode.Forbidden, (await companyAdmin.GetAsync($"/_probe/scope/report?companyId={otherCompany}", Ct)).StatusCode);

        // Admin: süzgeç yoksa tüm firmalar (null), verirse o firma.
        var all = await (await admin.GetAsync("/_probe/scope/report", Ct)).ReadJsonAsync();
        Assert.Equal(JsonValueKind.Null, all.GetProperty("companyId").ValueKind);

        var one = await (await admin.GetAsync($"/_probe/scope/report?companyId={otherCompany}", Ct)).ReadJsonAsync();
        Assert.Equal(otherCompany, one.GetProperty("companyId").GetGuid());

        var passenger = await factory.LoginAsSeedUserAsync(SeedUsers.PassengerEmail);
        Assert.Equal(HttpStatusCode.Forbidden, (await passenger.GetAsync("/_probe/scope/report", Ct)).StatusCode);
    }
}
