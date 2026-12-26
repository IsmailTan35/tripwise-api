namespace TripWise.Api.Common.RateLimiting;

/// <summary>
/// Rate limit of the auth endpoints (login, register, refresh); the "RateLimiting:Auth" section. Environment variable
/// equivalent: <c>RateLimiting__Auth__PermitLimit</c>. Integration tests turn it off with <c>Enabled=false</c>.
/// </summary>
public sealed class AuthRateLimitOptions
{
    public const string SectionName = "RateLimiting:Auth";

    public bool Enabled { get; set; } = true;

    /// <summary>Number of requests allowed per IP and endpoint within one window.</summary>
    public int PermitLimit { get; set; } = 10;

    /// <summary>Window length (seconds).</summary>
    public int WindowSeconds { get; set; } = 60;
}
