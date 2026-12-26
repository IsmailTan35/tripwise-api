using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using TripWise.Application.Common.Security;
using TripWise.Application.Features.Auth;
using TripWise.IntegrationTests.Infrastructure;
using TripWise.Infrastructure.Identity;
using TripWise.Infrastructure.Persistence;
using TripWise.Infrastructure.Persistence.Seed;

namespace TripWise.IntegrationTests.Auth;

/// <summary>Register, login, lockout and <c>me</c>: HTTP → controller → Identity → real SQL Server.</summary>
[Collection(IntegrationTestGroup.Name)]
public sealed class AuthFlowTests(TripWiseApiFactory factory) : IAsyncLifetime
{
    private readonly HttpClient _client = factory.CreateAnonymousClient();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => await factory.ResetDatabaseAsync();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Register_then_login_then_me_returns_the_same_passenger()
    {
        var (email, password) = (AuthApi.NewEmail(), AuthApi.NewPassword());

        var registered = await _client.RegisterAsync(email, password);

        Assert.Equal(email, registered.User.Email);
        Assert.Equal("Test Yolcu", registered.User.FullName);
        Assert.Equal([Roles.Passenger], registered.User.Roles);
        Assert.Null(registered.User.CompanyId);
        Assert.NotEmpty(registered.RefreshToken);

        var loggedIn = await _client.LoginAsync(email, password);
        var me = await factory.CreateClientWithToken(loggedIn.AccessToken).GetFromJsonAsync<UserDto>("/api/auth/me", Ct);

        Assert.NotNull(me);
        Assert.Equal(registered.User.Id, me.Id);
        Assert.Equal(email, me.Email);
        Assert.Equal([Roles.Passenger], me.Roles);
    }

    [Fact]
    public async Task Auth_response_matches_the_web_client_contract()
    {
        var response = await _client.PostRegisterAsync(AuthApi.NewEmail(), AuthApi.NewPassword());
        var json = await response.ReadJsonAsync();

        // tripwise-next-web/lib/api/auth.ts: AuthTokens { accessToken, refreshToken, expiresAt } & { user?: User }
        Assert.Equal(JsonValueKind.String, json.GetProperty("accessToken").ValueKind);
        Assert.Equal(JsonValueKind.String, json.GetProperty("refreshToken").ValueKind);
        Assert.True(json.GetProperty("expiresAt").GetDateTimeOffset() > DateTimeOffset.UtcNow);
        Assert.EndsWith("Z", json.GetProperty("expiresAt").GetString(), StringComparison.Ordinal);

        var user = json.GetProperty("user");
        Assert.True(user.TryGetProperty("id", out _));
        Assert.True(user.TryGetProperty("email", out _));
        Assert.True(user.TryGetProperty("fullName", out _));
        Assert.Equal(Roles.Passenger, user.GetProperty("roles")[0].GetString());
        Assert.Equal(JsonValueKind.Null, user.GetProperty("companyId").ValueKind);
    }

    [Fact]
    public async Task Access_token_carries_the_agreed_claims_and_expires_when_the_response_says()
    {
        var jwtOptions = factory.Services.GetRequiredService<IOptions<JwtOptions>>().Value;
        var companyId = await factory.GetCompanyIdAsync(SeedUsers.CompanyAdminCompanySlug);

        var auth = await _client.LoginAsync(SeedUsers.CompanyAdminEmail, factory.SeedUserPassword);
        var token = new JsonWebToken(auth.AccessToken);

        Assert.Equal(auth.User.Id.ToString(), token.GetClaim(TripWiseClaimTypes.UserId).Value);
        Assert.Equal(SeedUsers.CompanyAdminEmail, token.GetClaim(TripWiseClaimTypes.Email).Value);
        Assert.Equal([Roles.CompanyAdmin], token.Claims.Where(c => c.Type == TripWiseClaimTypes.Role).Select(c => c.Value));
        Assert.Equal(companyId.ToString(), token.GetClaim(TripWiseClaimTypes.CompanyId).Value);
        Assert.Equal(jwtOptions.Issuer, token.Issuer);
        Assert.Equal(auth.ExpiresAt, token.ValidTo);
        Assert.Equal(TimeSpan.FromMinutes(jwtOptions.AccessTokenMinutes), token.ValidTo - token.ValidFrom);

        // The token goes through the application's real validation pipeline and populates ICurrentUser.
        var whoAmI = await (await factory.CreateClientWithToken(auth.AccessToken).GetAsync("/_probe/whoami", Ct)).ReadJsonAsync();
        Assert.Equal(companyId, whoAmI.GetProperty("companyId").GetGuid());
        Assert.Equal(auth.User.Id, whoAmI.GetProperty("userId").GetGuid());
    }

    [Fact]
    public async Task Register_with_existing_email_returns_409()
    {
        var response = await _client.PostRegisterAsync(SeedUsers.PassengerEmail.ToUpperInvariant(), AuthApi.NewPassword());

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("auth.email_taken", (await response.ReadProblemAsync()).GetProperty("code").GetString());
    }

    [Theory]
    [InlineData("kisa1A", "password")]
    [InlineData("hicrakamyokAA", "password")]
    [InlineData("hicbuyukharfyok1", "password")]
    public async Task Register_with_weak_password_returns_field_level_validation_error(string password, string field)
    {
        var response = await _client.PostRegisterAsync(AuthApi.NewEmail(), password);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var problem = await response.ReadProblemAsync();
        Assert.Equal("validation.failed", problem.GetProperty("code").GetString());
        Assert.True(problem.GetProperty("errors").TryGetProperty(field, out _));
    }

    [Fact]
    public async Task Register_with_missing_fields_reports_each_field_in_turkish()
    {
        var response = await _client.PostAsJsonAsync("/api/auth/register", new { }, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var errors = (await response.ReadProblemAsync()).GetProperty("errors");
        Assert.Equal("E-posta zorunludur.", errors.GetProperty("email")[0].GetString());
        Assert.Equal("Parola zorunludur.", errors.GetProperty("password")[0].GetString());
        Assert.Equal("Ad soyad zorunludur.", errors.GetProperty("fullName")[0].GetString());
    }

    [Fact]
    public async Task Registered_password_is_stored_only_as_a_hash()
    {
        var (email, password) = (AuthApi.NewEmail(), AuthApi.NewPassword());
        await _client.RegisterAsync(email, password);

        await using var scope = factory.Services.CreateAsyncScope();
        var user = await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().FindByEmailAsync(email);

        Assert.NotNull(user?.PasswordHash);
        Assert.DoesNotContain(password, user.PasswordHash, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Wrong_password_and_unknown_email_get_the_identical_response()
    {
        var wrongPassword = await _client.PostLoginAsync(SeedUsers.PassengerEmail, AuthApi.NewPassword());
        var unknownEmail = await _client.PostLoginAsync(AuthApi.NewEmail(), AuthApi.NewPassword());

        Assert.Equal(HttpStatusCode.Unauthorized, wrongPassword.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, unknownEmail.StatusCode);

        var first = await wrongPassword.ReadProblemAsync();
        var second = await unknownEmail.ReadProblemAsync();

        // The response must not reveal whether the e-mail is registered: code, title and detail are exactly the same.
        Assert.Equal("auth.invalid_credentials", first.GetProperty("code").GetString());
        Assert.Equal(first.GetProperty("code").GetString(), second.GetProperty("code").GetString());
        Assert.Equal(first.GetProperty("title").GetString(), second.GetProperty("title").GetString());
        Assert.Equal(first.GetProperty("detail").GetString(), second.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Account_locks_after_repeated_failures_and_rejects_even_the_correct_password()
    {
        var (email, password) = (AuthApi.NewEmail(), AuthApi.NewPassword());
        await _client.RegisterAsync(email, password);

        var maxAttempts = factory.Services.GetRequiredService<IOptions<IdentityOptions>>().Value.Lockout.MaxFailedAccessAttempts;

        for (var attempt = 0; attempt < maxAttempts; attempt++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await _client.PostLoginAsync(email, "Yanlis-Parola-1")).StatusCode);
        }

        // While locked out the correct password is rejected too, and the response is the same as for a wrong password (the lockout does not leak).
        var locked = await _client.PostLoginAsync(email, password);
        Assert.Equal(HttpStatusCode.Unauthorized, locked.StatusCode);
        Assert.Equal("auth.invalid_credentials", (await locked.ReadProblemAsync()).GetProperty("code").GetString());

        await using var scope = factory.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await users.FindByEmailAsync(email);

        Assert.NotNull(user);
        Assert.True(await users.IsLockedOutAsync(user));
        Assert.InRange(user.LockoutEnd!.Value, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddHours(1));

        // Once the lockout period expires (here it is ended manually) the correct password works again.
        await users.SetLockoutEndDateAsync(user, DateTimeOffset.UtcNow.AddSeconds(-1));
        await _client.LoginAsync(email, password);
    }

    [Fact]
    public async Task Successful_login_resets_the_failure_counter()
    {
        var (email, password) = (AuthApi.NewEmail(), AuthApi.NewPassword());
        await _client.RegisterAsync(email, password);

        await _client.PostLoginAsync(email, "Yanlis-Parola-1");
        await _client.PostLoginAsync(email, "Yanlis-Parola-1");
        await _client.LoginAsync(email, password);

        await using var scope = factory.Services.CreateAsyncScope();
        var user = await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().FindByEmailAsync(email);

        Assert.Equal(0, user!.AccessFailedCount);
    }

    [Fact]
    public async Task Me_without_token_returns_401()
    {
        var response = await _client.GetAsync("/api/auth/me", Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        await response.ReadProblemAsync();
    }

    [Fact]
    public async Task Me_with_token_of_a_user_that_no_longer_exists_returns_401()
    {
        // A user with a valid signature but no matching row in the database (e.g. the account was deleted).
        var response = await factory.CreateClientAs(Roles.Passenger).GetAsync("/api/auth/me", Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("auth.session_invalid", (await response.ReadProblemAsync()).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Refresh_token_is_stored_only_as_a_sha256_hash()
    {
        var auth = await _client.RegisterAsync(AuthApi.NewEmail(), AuthApi.NewPassword());

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TripWiseDbContext>();
        var stored = await db.RefreshTokens.AsNoTracking().SingleAsync(t => t.UserId == auth.User.Id, Ct);

        Assert.NotEqual(auth.RefreshToken, stored.TokenHash);
        Assert.Equal(RefreshTokenValue.Hash(auth.RefreshToken), stored.TokenHash);
        Assert.Equal(RefreshTokenValue.HashLength, stored.TokenHash.Length);
        Assert.Null(stored.RevokedAt);
    }
}
