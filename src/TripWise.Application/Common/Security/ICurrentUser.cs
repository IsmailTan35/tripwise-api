namespace TripWise.Application.Common.Security;

/// <summary>
/// The user making the request. Services depend on this interface, not on HttpContext; so the Application layer
/// does not know ASP.NET and tests can supply a fake user.
/// </summary>
public interface ICurrentUser
{
    bool IsAuthenticated { get; }

    /// <summary>Null when not signed in.</summary>
    Guid? UserId { get; }

    string? Email { get; }

    IReadOnlyCollection<string> Roles { get; }

    /// <summary>If the user belongs to a company (CompanyAdmin), that company's id.</summary>
    Guid? CompanyId { get; }

    bool IsInRole(string role);

    /// <summary>An Admin can manage every company, a CompanyAdmin only their own.</summary>
    bool CanManageCompany(Guid companyId);

    /// <summary>Returns the user id; throws when not signed in. Used on [Authorize] endpoints.</summary>
    Guid RequireUserId();
}
