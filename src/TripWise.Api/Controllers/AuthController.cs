using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using TripWise.Api.Common;
using TripWise.Api.Common.RateLimiting;
using TripWise.Application.Common.Security;
using TripWise.Application.Features.Auth;

namespace TripWise.Api.Controllers;

/// <summary>Registration, login and session management.</summary>
[Route("api/auth")]
[Tags("Auth")]
public sealed class AuthController(IAuthService auth) : ApiControllerBase
{
    private ClientInfo Client => new(HttpContext.Connection.RemoteIpAddress?.ToString(), Request.Headers.UserAgent.ToString());

    /// <summary>Creates a passenger account and starts the session.</summary>
    [HttpPost("register")]
    [AllowAnonymous]
    [EnableRateLimiting(AuthRateLimiterPolicy.Name)]
    [ProducesResponseType<AuthResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status429TooManyRequests, "application/problem+json")]
    public async Task<ActionResult<AuthResponse>> Register(RegisterRequest request, CancellationToken cancellationToken) =>
        FromResult(await auth.RegisterAsync(request, Client, cancellationToken));

    /// <summary>Login with email and password. A wrong email and a wrong password get the same response.</summary>
    [HttpPost("login")]
    [AllowAnonymous]
    [EnableRateLimiting(AuthRateLimiterPolicy.Name)]
    [ProducesResponseType<AuthResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status429TooManyRequests, "application/problem+json")]
    public async Task<ActionResult<AuthResponse>> Login(LoginRequest request, CancellationToken cancellationToken) =>
        FromResult(await auth.LoginAsync(request, Client, cancellationToken));

    /// <summary>
    /// Exchanges the refresh token for a new access + refresh pair. The submitted token cannot be used
    /// again; if it is sent again, all of the user's sessions are closed.
    /// </summary>
    // No access token is required: this endpoint is called precisely when the access token has expired.
    [HttpPost("refresh")]
    [AllowAnonymous]
    [EnableRateLimiting(AuthRateLimiterPolicy.Name)]
    [ProducesResponseType<AuthResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status429TooManyRequests, "application/problem+json")]
    public async Task<ActionResult<AuthResponse>> Refresh(RefreshRequest request, CancellationToken cancellationToken) =>
        FromResult(await auth.RefreshAsync(request, Client, cancellationToken));

    /// <summary>Revokes the refresh token. Returns 204 even if the token is unknown.</summary>
    // No access token is required: it may have expired and the user must still be able to log out.
    // Possessing the refresh token is sufficient authority to revoke it.
    [HttpPost("logout")]
    [AllowAnonymous]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<ActionResult> Logout(LogoutRequest request, CancellationToken cancellationToken) =>
        FromResult(await auth.LogoutAsync(request, cancellationToken));

    /// <summary>The signed-in user.</summary>
    [HttpGet("me")]
    [Authorize(Policy = Policies.Authenticated)]
    [ProducesResponseType<UserDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    public async Task<ActionResult<UserDto>> Me(CancellationToken cancellationToken) =>
        FromResult(await auth.GetCurrentUserAsync(cancellationToken));
}
