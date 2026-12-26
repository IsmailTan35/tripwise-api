using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TripWise.Application.Features.Auth;
using TripWise.IntegrationTests.Infrastructure;
using TripWise.Infrastructure.Persistence;
using TripWise.Infrastructure.Persistence.Seed;

namespace TripWise.IntegrationTests.Auth;

/// <summary>Shared helpers of the auth tests: register, login and refresh through the real endpoints.</summary>
internal static class AuthApi
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>A password that satisfies the password rules and differs on every call (no password is hard-coded).</summary>
    public static string NewPassword() => $"Tw1{Guid.NewGuid():N}";

    public static string NewEmail() => $"user-{Guid.NewGuid():N}@test.local";

    public static Task<HttpResponseMessage> PostRegisterAsync(this HttpClient client, string email, string password, string fullName = "Test Yolcu") =>
        client.PostAsJsonAsync("/api/auth/register", new RegisterRequest(fullName, email, password), Ct);

    public static Task<HttpResponseMessage> PostLoginAsync(this HttpClient client, string email, string password) =>
        client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, password), Ct);

    public static Task<HttpResponseMessage> PostRefreshAsync(this HttpClient client, string refreshToken) =>
        client.PostAsJsonAsync("/api/auth/refresh", new RefreshRequest(refreshToken), Ct);

    public static Task<HttpResponseMessage> PostLogoutAsync(this HttpClient client, string refreshToken) =>
        client.PostAsJsonAsync("/api/auth/logout", new LogoutRequest(refreshToken), Ct);

    public static async Task<AuthResponse> RegisterAsync(this HttpClient client, string email, string password) =>
        await ReadAuthAsync(await client.PostRegisterAsync(email, password));

    public static async Task<AuthResponse> LoginAsync(this HttpClient client, string email, string password) =>
        await ReadAuthAsync(await client.PostLoginAsync(email, password));

    public static async Task<AuthResponse> RefreshAsync(this HttpClient client, string refreshToken) =>
        await ReadAuthAsync(await client.PostRefreshAsync(refreshToken));

    public static async Task<AuthResponse> ReadAuthAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var auth = await response.Content.ReadFromJsonAsync<AuthResponse>(Ct);
        Assert.NotNull(auth);
        return auth;
    }

    /// <summary>A new client carrying the given access token.</summary>
    public static HttpClient CreateClientWithToken(this TripWiseApiFactory factory, string accessToken)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return client;
    }

    /// <summary>Performs a real login with the seed user and returns a client carrying the access token.</summary>
    public static async Task<HttpClient> LoginAsSeedUserAsync(this TripWiseApiFactory factory, string email)
    {
        var auth = await factory.CreateAnonymousClient().LoginAsync(email, factory.SeedUserPassword);
        return factory.CreateClientWithToken(auth.AccessToken);
    }

    public static Task<HttpClient> LoginAsAdminAsync(this TripWiseApiFactory factory) =>
        factory.LoginAsSeedUserAsync(SeedUsers.AdminEmail);

    public static async Task<Guid> GetCompanyIdAsync(this TripWiseApiFactory factory, string slug)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TripWiseDbContext>();
        return await db.Companies.Where(c => c.Slug == slug).Select(c => c.Id).SingleAsync(Ct);
    }
}
