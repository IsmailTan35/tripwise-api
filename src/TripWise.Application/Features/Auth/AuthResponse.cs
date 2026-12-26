namespace TripWise.Application.Features.Auth;

/// <summary>The signed-in user. Counterpart of the <c>User</c> type in the UI.</summary>
/// <param name="CompanyId">Set only for a CompanyAdmin.</param>
public sealed record UserDto(Guid Id, string Email, string FullName, IReadOnlyList<string> Roles, Guid? CompanyId);

/// <summary>
/// Shared response of the register, login and refresh endpoints. Counterpart of the <c>AuthResponse</c> type in the UI.
/// </summary>
/// <param name="AccessToken">Short-lived JWT; sent in the <c>Authorization: Bearer</c> header on every request.</param>
/// <param name="RefreshToken">
/// Long-lived, single-use random string. Sent only to the <c>/api/auth/refresh</c> and <c>/api/auth/logout</c>
/// endpoints; replaced with a new one on every refresh.
/// </param>
/// <param name="ExpiresAt">Expiry time of the access token (UTC).</param>
public sealed record AuthResponse(string AccessToken, string RefreshToken, DateTime ExpiresAt, UserDto User);
