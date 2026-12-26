using TripWise.Application.Common.Results;

namespace TripWise.Application.Features.Auth;

/// <summary>
/// Registration, login and session refresh. Its implementation is in Infrastructure because it needs ASP.NET Core
/// Identity's <c>UserManager</c> class; Application knows only this interface.
/// </summary>
public interface IAuthService
{
    /// <summary>Creates a passenger account and starts the session.</summary>
    Task<Result<AuthResponse>> RegisterAsync(RegisterRequest request, ClientInfo client, CancellationToken cancellationToken);

    Task<Result<AuthResponse>> LoginAsync(LoginRequest request, ClientInfo client, CancellationToken cancellationToken);

    /// <summary>Consumes the refresh token and issues a new pair (rotation).</summary>
    Task<Result<AuthResponse>> RefreshAsync(RefreshRequest request, ClientInfo client, CancellationToken cancellationToken);

    /// <summary>Revokes the refresh token. Returns success even if the token is unknown (leaks no information).</summary>
    Task<Result> LogoutAsync(LogoutRequest request, CancellationToken cancellationToken);

    /// <summary>The owner of the access token; the data is read from the database, not from the token.</summary>
    Task<Result<UserDto>> GetCurrentUserAsync(CancellationToken cancellationToken);
}
