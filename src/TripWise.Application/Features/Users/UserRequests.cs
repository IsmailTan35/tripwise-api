using TripWise.Application.Common.Paging;

namespace TripWise.Application.Features.Users;

/// <summary>Query parameters of <c>GET /api/admin/users</c>.</summary>
public sealed class UserListQuery : PageRequest
{
    /// <summary>Text contained in the e-mail or the full name.</summary>
    public string? Search { get; set; }

    /// <summary>Only users in this role (<c>Passenger</c>, <c>CompanyAdmin</c>, <c>Admin</c>).</summary>
    public string? Role { get; set; }

    /// <summary>Only users linked to this company.</summary>
    public Guid? CompanyId { get; set; }

    /// <summary>true: only disabled accounts; false: only active accounts; empty: all.</summary>
    public bool? IsDisabled { get; set; }
}

/// <summary>Body of <c>PUT /api/admin/users/{id}/roles</c>: the user's roles are <b>replaced</b> with this list.</summary>
public sealed record SetUserRolesRequest(IReadOnlyList<string>? Roles);

/// <summary>Body of <c>PUT /api/admin/users/{id}/company</c>.</summary>
public sealed record AssignCompanyRequest(Guid? CompanyId);
