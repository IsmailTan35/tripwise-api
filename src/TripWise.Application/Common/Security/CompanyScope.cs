using TripWise.Application.Common.Results;

namespace TripWise.Application.Common.Security;

/// <summary>
/// Company scope: a <c>CompanyAdmin</c> may touch only their own company's resources, an <c>Admin</c> all of them.
/// Role policies (<see cref="Policies"/>) answer "may this role enter this endpoint"; the helpers here answer
/// "may this user touch <b>this company's</b> record". The two are used together.
/// </summary>
/// <example>
/// In a service (after the resource has been loaded from the database):
/// <code>
/// var scope = currentUser.EnsureCanManageCompany(bus.CompanyId);
/// if (scope.IsFailure) return scope.Error;
/// </code>
/// In a list/report query:
/// <code>
/// var filter = currentUser.ResolveCompanyFilter(query.CompanyId);
/// if (filter.IsFailure) return filter.Error;
/// if (filter.Value is { } companyId) trips = trips.Where(t => t.CompanyId == companyId);
/// </code>
/// If the company id is in the route, a single line in the controller:
/// <code>[Authorize(Policy = CompanyScope.PolicyName)]  // route: api/admin/companies/{companyId:guid}/buses</code>
/// </example>
public static class CompanyScope
{
    /// <summary>
    /// Policy that checks company scope against the <c>{companyId}</c> route value. Returns 401 when not signed in,
    /// 403 when the company is not the user's. If the route has no <c>companyId</c> it fails closed and denies.
    /// </summary>
    public const string PolicyName = "CompanyScope";

    /// <summary>Name of the route parameter read by the <see cref="PolicyName"/> policy.</summary>
    public const string RouteParameter = "companyId";

    public static readonly AppError Forbidden = AppError.Forbidden(
        "company.forbidden",
        "Bu firmanın kayıtlarını yönetme yetkiniz yok.");

    /// <summary>
    /// Returns success if the user can manage this company, otherwise an error that maps to 403.
    /// It is the <c>Result</c>-returning form of <see cref="ICurrentUser.CanManageCompany"/>.
    /// </summary>
    // "this ICurrentUser": extension method. Called as currentUser.EnsureCanManageCompany(id); it adds behaviour
    // without adding a method to the interface (no TypeScript equivalent; the closest is a helper function).
    public static Result EnsureCanManageCompany(this ICurrentUser user, Guid companyId)
    {
        ArgumentNullException.ThrowIfNull(user);
        return user.CanManageCompany(companyId) ? Result.Success() : Forbidden;
    }

    /// <summary>
    /// Determines the company filter to apply in list and report queries.
    /// <list type="bullet">
    /// <item><c>Admin</c>: filters by any company they ask for; if <paramref name="requestedCompanyId"/> is empty there is no filter (returns null).</item>
    /// <item><c>CompanyAdmin</c>: always returns their own company; an error if they ask for another one.</item>
    /// <item>Others: error.</item>
    /// </list>
    /// </summary>
    public static Result<Guid?> ResolveCompanyFilter(this ICurrentUser user, Guid? requestedCompanyId = null)
    {
        ArgumentNullException.ThrowIfNull(user);

        if (user.IsInRole(Roles.Admin))
        {
            return Result.Success(requestedCompanyId);
        }

        if (user.IsInRole(Roles.CompanyAdmin)
            && user.CompanyId is { } ownCompanyId
            && (requestedCompanyId is null || requestedCompanyId == ownCompanyId))
        {
            return Result.Success<Guid?>(ownCompanyId);
        }

        return Forbidden;
    }
}
