using Microsoft.AspNetCore.Authorization;
using TripWise.Application.Common.Security;

namespace TripWise.Api.Common.Security;

/// <summary>The "user must be able to manage this company" requirement. Which company it is, is read from the resource being checked.</summary>
internal sealed class CompanyScopeRequirement : IAuthorizationRequirement;

/// <summary>
/// Resource-based authorization: role policies look only at the user, whereas this handler evaluates
/// the user together with the <b>resource</b> (the company id). It works in two ways:
/// <list type="bullet">
/// <item><c>[Authorize(Policy = CompanyScope.PolicyName)]</c>: the resource is the HTTP request; the company is read
/// from the <c>{companyId}</c> value in the route.</item>
/// <item><c>IAuthorizationService.AuthorizeAsync(User, companyId, CompanyScope.PolicyName)</c>: the resource is the
/// company id itself (e.g. after the record has been loaded from the database).</item>
/// </list>
/// If the requirement is not met nothing is done; ASP.NET treats that as a denial (401 if not signed in, 403 otherwise).
/// </summary>
internal sealed class CompanyScopeAuthorizationHandler(ICurrentUser currentUser) : AuthorizationHandler<CompanyScopeRequirement>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, CompanyScopeRequirement requirement)
    {
        // "switch expression" + pattern matching: the company id is extracted according to the resource's type.
        Guid? companyId = context.Resource switch
        {
            Guid id => id,
            HttpContext http when Guid.TryParse(http.GetRouteValue(CompanyScope.RouteParameter)?.ToString(), out var id) => id,
            _ => null,
        };

        // The rule lives in one place: Admin manages every company, CompanyAdmin only its own.
        if (companyId is { } value && currentUser.CanManageCompany(value))
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}
