using System.Net;
using Microsoft.AspNetCore.Hosting;
using TripWise.IntegrationTests.Infrastructure;

namespace TripWise.IntegrationTests.Auth;

/// <summary>
/// Rate limit. The limit is off in the shared fixture; this class starts a second application instance connected to the
/// same containers with a low limit (WithWebHostBuilder: a copy with modified settings).
/// </summary>
[Collection(IntegrationTestGroup.Name)]
public sealed class RateLimitTests(TripWiseApiFactory factory)
{
    private const int PermitLimit = 3;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Login_register_and_refresh_are_limited_per_endpoint_and_return_429_problem_details()
    {
        await using var limited = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("RateLimiting:Auth:Enabled", "true");
            builder.UseSetting("RateLimiting:Auth:PermitLimit", PermitLimit.ToString(System.Globalization.CultureInfo.InvariantCulture));
            builder.UseSetting("RateLimiting:Auth:WindowSeconds", "300");
        });

        var client = limited.CreateClient();

        for (var i = 0; i < PermitLimit; i++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostLoginAsync(AuthApi.NewEmail(), AuthApi.NewPassword())).StatusCode);
        }

        var rejected = await client.PostLoginAsync(AuthApi.NewEmail(), AuthApi.NewPassword());

        Assert.Equal(HttpStatusCode.TooManyRequests, rejected.StatusCode);
        Assert.True(rejected.Headers.RetryAfter?.Delta > TimeSpan.Zero);
        Assert.Equal("rate_limit.exceeded", (await rejected.ReadProblemAsync()).GetProperty("code").GetString());

        // The limit is per endpoint: even when the login quota is used up, refresh and register use their own quotas.
        for (var i = 0; i < PermitLimit; i++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostRefreshAsync("bilinmeyen-belirtec")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await client.PostRegisterAsync(AuthApi.NewEmail(), AuthApi.NewPassword())).StatusCode);
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.PostRefreshAsync("bilinmeyen-belirtec")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.PostRegisterAsync(AuthApi.NewEmail(), AuthApi.NewPassword())).StatusCode);

        // Endpoints that are not rate limited are unaffected.
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostLogoutAsync("bilinmeyen-belirtec")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/stations", Ct)).StatusCode);
    }

    [Fact]
    public async Task Shared_test_host_has_the_limit_switched_off()
    {
        var client = factory.CreateAnonymousClient();

        for (var i = 0; i < 15; i++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostRefreshAsync("bilinmeyen-belirtec")).StatusCode);
        }
    }
}
