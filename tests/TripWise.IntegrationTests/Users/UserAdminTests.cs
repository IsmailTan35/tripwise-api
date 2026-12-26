using System.Net;
using System.Net.Http.Json;
using TripWise.Application.Common.Paging;
using TripWise.Application.Common.Security;
using TripWise.Application.Features.Auth;
using TripWise.Application.Features.Users;
using TripWise.IntegrationTests.Auth;
using TripWise.IntegrationTests.Infrastructure;
using TripWise.Infrastructure.Persistence.Seed;

namespace TripWise.IntegrationTests.Users;

/// <summary>Admin's user management: <c>/api/admin/users</c>.</summary>
[Collection(IntegrationTestGroup.Name)]
public sealed class UserAdminTests(TripWiseApiFactory factory) : IAsyncLifetime
{
    private const string OtherCompanySlug = "ege-yildizi";

    private readonly HttpClient _anonymous = factory.CreateAnonymousClient();
    private HttpClient _admin = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await factory.ResetDatabaseAsync();
        _admin = await factory.LoginAsAdminAsync();
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task List_returns_users_with_roles_and_company_in_paged_envelope()
    {
        var page = await _admin.GetFromJsonAsync<PagedResult<AdminUserDto>>("/api/admin/users", Ct);

        Assert.NotNull(page);
        Assert.Equal(3, page.TotalCount);
        Assert.Equal(
            [SeedUsers.AdminEmail, SeedUsers.CompanyAdminEmail, SeedUsers.PassengerEmail],
            page.Items.Select(u => u.Email));

        var companyAdmin = page.Items.Single(u => u.Email == SeedUsers.CompanyAdminEmail);
        Assert.Equal([Roles.CompanyAdmin], companyAdmin.Roles);
        Assert.Equal(await factory.GetCompanyIdAsync(SeedUsers.CompanyAdminCompanySlug), companyAdmin.CompanyId);
        Assert.Equal("Poyraz Turizm", companyAdmin.CompanyName);
        Assert.False(companyAdmin.IsDisabled);

        var admin = page.Items.Single(u => u.Email == SeedUsers.AdminEmail);
        Assert.Equal([Roles.Admin], admin.Roles);
        Assert.Null(admin.CompanyId);
        Assert.Null(admin.CompanyName);
    }

    [Fact]
    public async Task List_supports_paging_search_and_filters()
    {
        for (var i = 0; i < 3; i++)
        {
            await _anonymous.RegisterAsync(AuthApi.NewEmail(), AuthApi.NewPassword());
        }

        var secondPage = await _admin.GetFromJsonAsync<PagedResult<AdminUserDto>>("/api/admin/users?page=2&pageSize=4", Ct);
        Assert.Equal(6, secondPage!.TotalCount);
        Assert.Equal(2, secondPage.Items.Count);

        var passengers = await _admin.GetFromJsonAsync<PagedResult<AdminUserDto>>($"/api/admin/users?role={Roles.Passenger}", Ct);
        Assert.Equal(4, passengers!.TotalCount);
        Assert.All(passengers.Items, u => Assert.Contains(Roles.Passenger, u.Roles));

        var byEmail = await _admin.GetFromJsonAsync<PagedResult<AdminUserDto>>("/api/admin/users?search=poyraz", Ct);
        Assert.Equal(SeedUsers.CompanyAdminEmail, Assert.Single(byEmail!.Items).Email);

        var byName = await _admin.GetFromJsonAsync<PagedResult<AdminUserDto>>("/api/admin/users?search=Deneme", Ct);
        Assert.Equal(SeedUsers.PassengerEmail, Assert.Single(byName!.Items).Email);

        var companyId = await factory.GetCompanyIdAsync(SeedUsers.CompanyAdminCompanySlug);
        var byCompany = await _admin.GetFromJsonAsync<PagedResult<AdminUserDto>>($"/api/admin/users?companyId={companyId}", Ct);
        Assert.Equal(SeedUsers.CompanyAdminEmail, Assert.Single(byCompany!.Items).Email);

        var invalid = await _admin.GetAsync("/api/admin/users?role=Kaptan&pageSize=0", Ct);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

        var errors = (await invalid.ReadProblemAsync()).GetProperty("errors");
        Assert.True(errors.TryGetProperty("role", out _));
        Assert.True(errors.TryGetProperty("pageSize", out _));
    }

    [Fact]
    public async Task GetById_returns_user_and_unknown_id_returns_404()
    {
        var id = await factory.GetSeedUserIdAsync(SeedUsers.PassengerEmail);

        var user = await _admin.GetFromJsonAsync<AdminUserDto>($"/api/admin/users/{id}", Ct);
        Assert.Equal(SeedUsers.PassengerEmail, user!.Email);

        var missing = await _admin.GetAsync($"/api/admin/users/{Guid.NewGuid()}", Ct);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal("user.not_found", (await missing.ReadProblemAsync()).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Assigning_a_company_makes_the_user_company_admin_scoped_to_that_company()
    {
        var (email, password) = (AuthApi.NewEmail(), AuthApi.NewPassword());
        var registered = await _anonymous.RegisterAsync(email, password);
        var company = await factory.GetCompanyIdAsync(OtherCompanySlug);
        var otherCompany = await factory.GetCompanyIdAsync(SeedUsers.CompanyAdminCompanySlug);

        var response = await _admin.PutAsJsonAsync($"/api/admin/users/{registered.User.Id}/company", new AssignCompanyRequest(company), Ct);
        var updated = await response.Content.ReadFromJsonAsync<AdminUserDto>(Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(company, updated!.CompanyId);
        Assert.Equal("Ege Yıldızı", updated.CompanyName);
        Assert.Equal([Roles.CompanyAdmin, Roles.Passenger], updated.Roles);

        // The token obtained at registration carries the old roles; the new permission arrives on the next refresh/login.
        var refreshed = await _anonymous.RefreshAsync(registered.RefreshToken);
        Assert.Equal(company, refreshed.User.CompanyId);
        Assert.Contains(Roles.CompanyAdmin, refreshed.User.Roles);

        var asCompanyAdmin = factory.CreateClientWithToken(refreshed.AccessToken);
        Assert.Equal(HttpStatusCode.OK, (await asCompanyAdmin.GetAsync($"/_probe/scope/companies/{company}/buses", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await asCompanyAdmin.GetAsync($"/_probe/scope/companies/{otherCompany}/buses", Ct)).StatusCode);
    }

    [Fact]
    public async Task Assigning_an_unknown_company_or_user_returns_404()
    {
        var userId = await factory.GetSeedUserIdAsync(SeedUsers.PassengerEmail);
        var company = await factory.GetCompanyIdAsync(OtherCompanySlug);

        var unknownCompany = await _admin.PutAsJsonAsync($"/api/admin/users/{userId}/company", new AssignCompanyRequest(Guid.NewGuid()), Ct);
        Assert.Equal(HttpStatusCode.NotFound, unknownCompany.StatusCode);
        Assert.Equal("user.company_not_found", (await unknownCompany.ReadProblemAsync()).GetProperty("code").GetString());

        var unknownUser = await _admin.PutAsJsonAsync($"/api/admin/users/{Guid.NewGuid()}/company", new AssignCompanyRequest(company), Ct);
        Assert.Equal(HttpStatusCode.NotFound, unknownUser.StatusCode);

        var empty = await _admin.PutAsJsonAsync($"/api/admin/users/{userId}/company", new { }, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
    }

    [Fact]
    public async Task Removing_the_company_takes_away_the_company_admin_role()
    {
        var id = await factory.GetSeedUserIdAsync(SeedUsers.CompanyAdminEmail);

        var response = await _admin.DeleteAsync($"/api/admin/users/{id}/company", Ct);
        var updated = await response.Content.ReadFromJsonAsync<AdminUserDto>(Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Null(updated!.CompanyId);

        // Their only role was CompanyAdmin; they became a passenger so as not to be left without a role.
        Assert.Equal([Roles.Passenger], updated.Roles);
    }

    [Fact]
    public async Task Set_roles_replaces_the_role_set()
    {
        var id = await factory.GetSeedUserIdAsync(SeedUsers.PassengerEmail);

        var response = await _admin.PutAsJsonAsync($"/api/admin/users/{id}/roles", new SetUserRolesRequest([Roles.Admin]), Ct);
        var updated = await response.Content.ReadFromJsonAsync<AdminUserDto>(Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal([Roles.Admin], updated!.Roles);

        // The new role is reflected in the token on a real login and opens the Admin endpoint.
        var promoted = await factory.LoginAsSeedUserAsync(SeedUsers.PassengerEmail);
        Assert.Equal(HttpStatusCode.OK, (await promoted.GetAsync("/api/admin/users", Ct)).StatusCode);
    }

    [Fact]
    public async Task Company_admin_role_requires_a_company_and_dropping_it_clears_the_company()
    {
        var passengerId = await factory.GetSeedUserIdAsync(SeedUsers.PassengerEmail);

        var withoutCompany = await _admin.PutAsJsonAsync($"/api/admin/users/{passengerId}/roles", new SetUserRolesRequest([Roles.CompanyAdmin]), Ct);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, withoutCompany.StatusCode);
        Assert.Equal("user.company_required", (await withoutCompany.ReadProblemAsync()).GetProperty("code").GetString());

        var companyAdminId = await factory.GetSeedUserIdAsync(SeedUsers.CompanyAdminEmail);
        var demoted = await _admin.PutAsJsonAsync($"/api/admin/users/{companyAdminId}/roles", new SetUserRolesRequest([Roles.Passenger]), Ct);
        var updated = await demoted.Content.ReadFromJsonAsync<AdminUserDto>(Ct);

        Assert.Equal([Roles.Passenger], updated!.Roles);
        Assert.Null(updated.CompanyId);
    }

    [Fact]
    public async Task Set_roles_rejects_invalid_input_and_self_demotion()
    {
        var passengerId = await factory.GetSeedUserIdAsync(SeedUsers.PassengerEmail);
        var adminId = await factory.GetSeedUserIdAsync(SeedUsers.AdminEmail);

        var unknownRole = await _admin.PutAsJsonAsync($"/api/admin/users/{passengerId}/roles", new SetUserRolesRequest(["Kaptan"]), Ct);
        var noRoles = await _admin.PutAsJsonAsync($"/api/admin/users/{passengerId}/roles", new SetUserRolesRequest([]), Ct);
        var selfDemotion = await _admin.PutAsJsonAsync($"/api/admin/users/{adminId}/roles", new SetUserRolesRequest([Roles.Passenger]), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, unknownRole.StatusCode);
        Assert.True((await unknownRole.ReadProblemAsync()).GetProperty("errors").TryGetProperty("roles", out _));
        Assert.Equal(HttpStatusCode.BadRequest, noRoles.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, selfDemotion.StatusCode);
        Assert.Equal("user.cannot_demote_self", (await selfDemotion.ReadProblemAsync()).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Disabled_account_cannot_log_in_or_refresh_until_enabled_again()
    {
        var (email, password) = (AuthApi.NewEmail(), AuthApi.NewPassword());
        var session = await _anonymous.RegisterAsync(email, password);

        var disabled = await _admin.PostAsync($"/api/admin/users/{session.User.Id}/disable", null, Ct);
        Assert.Equal(HttpStatusCode.OK, disabled.StatusCode);
        Assert.True((await disabled.Content.ReadFromJsonAsync<AdminUserDto>(Ct))!.IsDisabled);

        // Correct password: account disabled (403). Wrong password: the usual 401, the account's status does not leak.
        var login = await _anonymous.PostLoginAsync(email, password);
        Assert.Equal(HttpStatusCode.Forbidden, login.StatusCode);
        Assert.Equal("auth.account_disabled", (await login.ReadProblemAsync()).GetProperty("code").GetString());

        var wrongPassword = await _anonymous.PostLoginAsync(email, AuthApi.NewPassword());
        Assert.Equal(HttpStatusCode.Unauthorized, wrongPassword.StatusCode);
        Assert.Equal("auth.invalid_credentials", (await wrongPassword.ReadProblemAsync()).GetProperty("code").GetString());

        // The open session has been closed: refresh is rejected, me returns 401.
        Assert.Equal(HttpStatusCode.Unauthorized, (await _anonymous.PostRefreshAsync(session.RefreshToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClientWithToken(session.AccessToken).GetAsync("/api/auth/me", Ct)).StatusCode);

        var filtered = await _admin.GetFromJsonAsync<PagedResult<AdminUserDto>>("/api/admin/users?isDisabled=true", Ct);
        Assert.Equal(email, Assert.Single(filtered!.Items).Email);

        var active = await _admin.GetFromJsonAsync<PagedResult<AdminUserDto>>("/api/admin/users?isDisabled=false", Ct);
        Assert.DoesNotContain(active!.Items, u => u.Email == email);

        // Failed attempts must not turn the indefinite lock into a temporary lock.
        for (var i = 0; i < 6; i++)
        {
            await _anonymous.PostLoginAsync(email, AuthApi.NewPassword());
        }

        Assert.Equal(HttpStatusCode.Forbidden, (await _anonymous.PostLoginAsync(email, password)).StatusCode);

        var enabled = await _admin.PostAsync($"/api/admin/users/{session.User.Id}/enable", null, Ct);
        Assert.False((await enabled.Content.ReadFromJsonAsync<AdminUserDto>(Ct))!.IsDisabled);

        var again = await _anonymous.LoginAsync(email, password);
        Assert.Equal(session.User.Id, again.User.Id);
    }

    [Fact]
    public async Task Admin_cannot_disable_own_account()
    {
        var adminId = await factory.GetSeedUserIdAsync(SeedUsers.AdminEmail);

        var response = await _admin.PostAsync($"/api/admin/users/{adminId}/disable", null, Ct);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("user.cannot_disable_self", (await response.ReadProblemAsync()).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Every_admin_user_endpoint_rejects_non_admins()
    {
        var id = await factory.GetSeedUserIdAsync(SeedUsers.PassengerEmail);
        var companyAdmin = await factory.LoginAsSeedUserAsync(SeedUsers.CompanyAdminEmail);

        HttpRequestMessage[] Requests() =>
        [
            new(HttpMethod.Get, "/api/admin/users"),
            new(HttpMethod.Get, $"/api/admin/users/{id}"),
            new(HttpMethod.Put, $"/api/admin/users/{id}/roles") { Content = JsonContent.Create(new SetUserRolesRequest([Roles.Admin])) },
            new(HttpMethod.Put, $"/api/admin/users/{id}/company") { Content = JsonContent.Create(new AssignCompanyRequest(Guid.NewGuid())) },
            new(HttpMethod.Delete, $"/api/admin/users/{id}/company"),
            new(HttpMethod.Post, $"/api/admin/users/{id}/disable"),
            new(HttpMethod.Post, $"/api/admin/users/{id}/enable"),
        ];

        foreach (var request in Requests())
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await _anonymous.SendAsync(request, Ct)).StatusCode);
        }

        foreach (var request in Requests())
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await companyAdmin.SendAsync(request, Ct)).StatusCode);
        }

        // None of them took effect.
        var user = await _admin.GetFromJsonAsync<AdminUserDto>($"/api/admin/users/{id}", Ct);
        Assert.Equal([Roles.Passenger], user!.Roles);
        Assert.False(user.IsDisabled);

        var login = await _anonymous.LoginAsync(SeedUsers.PassengerEmail, factory.SeedUserPassword);
        Assert.IsType<UserDto>(login.User);
    }
}
