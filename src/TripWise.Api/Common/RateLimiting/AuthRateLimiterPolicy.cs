using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace TripWise.Api.Common.RateLimiting;

/// <summary>
/// Rate limit policy of the auth endpoints. Applied by putting <c>[EnableRateLimiting(AuthRateLimiterPolicy.Name)]</c>
/// on the action. Fixed window: each IP can make <see cref="AuthRateLimitOptions.PermitLimit"/> requests per window
/// for each endpoint; anything beyond that gets 429.
/// </summary>
/// <remarks>
/// Account lockout protects a single account (5 failed attempts on one account). The rate limit instead cuts off
/// bulk attempts coming from a single source: an attacker can try a few passwords on every account (password
/// spraying) and proceed without ever hitting the lockout; this is what stops them.
/// </remarks>
internal sealed class AuthRateLimiterPolicy(IOptions<AuthRateLimitOptions> options) : IRateLimiterPolicy<string>
{
    public const string Name = "auth";

    // The response for a rejected request is written in one shared place for all policies (RateLimitingInstaller).
    public Func<OnRejectedContext, CancellationToken, ValueTask>? OnRejected => null;

    /// <summary>
    /// Tells which "bucket" the request falls into. The key is endpoint + client IP: login attempts do not consume
    /// the refresh allowance, and one client's attempts do not affect another.
    /// </summary>
    public RateLimitPartition<string> GetPartition(HttpContext httpContext)
    {
        var settings = options.Value;

        if (!settings.Enabled)
        {
            return RateLimitPartition.GetNoLimiter("auth:disabled");
        }

        var path = httpContext.Request.Path.Value?.ToUpperInvariant();
        var key = $"{path}|{httpContext.Connection.RemoteIpAddress}";

        return RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = settings.PermitLimit,
            Window = TimeSpan.FromSeconds(settings.WindowSeconds),

            // When the limit is exceeded the request is not queued; it is rejected immediately.
            QueueLimit = 0,
        });
    }
}
