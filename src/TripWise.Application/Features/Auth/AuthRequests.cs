namespace TripWise.Application.Features.Auth;

// Request bodies. The fields are deliberately declared "string?" (nullable): if a field is missing from the JSON, the
// Turkish message from our validators is returned instead of ASP.NET's English "field is required" error. Because the
// validator runs before the action, the service assumes these fields are populated.

/// <summary>Body of <c>POST /api/auth/register</c>.</summary>
public sealed record RegisterRequest(string? FullName, string? Email, string? Password);

/// <summary>Body of <c>POST /api/auth/login</c>.</summary>
public sealed record LoginRequest(string? Email, string? Password);

/// <summary>Body of <c>POST /api/auth/refresh</c>.</summary>
public sealed record RefreshRequest(string? RefreshToken);

/// <summary>Body of <c>POST /api/auth/logout</c>.</summary>
public sealed record LogoutRequest(string? RefreshToken);

/// <summary>
/// Traces of the client making the request; stored with the refresh token ("which device opened this session").
/// The controller fills it in, so the service does not need to know HttpContext.
/// </summary>
public sealed record ClientInfo(string? IpAddress, string? UserAgent)
{
    public static readonly ClientInfo Unknown = new(null, null);
}
