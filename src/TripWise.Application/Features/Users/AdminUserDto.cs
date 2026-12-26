namespace TripWise.Application.Features.Users;

/// <summary>A user row on the admin screen.</summary>
/// <param name="CompanyId">The id of the company if the user is linked to one (CompanyAdmin).</param>
/// <param name="IsDisabled">If the account is disabled the user cannot sign in or refresh the session.</param>
public sealed record AdminUserDto(
    Guid Id,
    string Email,
    string FullName,
    IReadOnlyList<string> Roles,
    Guid? CompanyId,
    string? CompanyName,
    bool IsDisabled,
    DateTime CreatedAt);
