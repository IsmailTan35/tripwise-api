using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TripWise.Api.Common;
using TripWise.Application.Common.Security;

namespace TripWise.IntegrationTests.Auth;

/// <summary>
/// Endpoints that exist only in the test assembly: for testing the three usage forms of company scope (the examples
/// in the README) without depending on a real feature.
/// </summary>
[Route("_probe/scope")]
public sealed class CompanyScopeProbeController(ICurrentUser currentUser, IAuthorizationService authorization) : ApiControllerBase
{
    /// <summary>Form 1: company id in the route, one-line policy.</summary>
    [HttpGet("companies/{companyId:guid}/buses")]
    [Authorize(Policy = CompanyScope.PolicyName)]
    public IActionResult ByRoute(Guid companyId) => Ok(new { companyId });

    /// <summary>If the policy is put on an endpoint with no companyId in its route, it must stay on the safe side and deny.</summary>
    [HttpGet("no-company-in-route")]
    [Authorize(Policy = CompanyScope.PolicyName)]
    public IActionResult WithoutRouteParameter() => NoContent();

    /// <summary>Form 2: in the service, after the resource is loaded (here the "resource's company" comes from the query).</summary>
    [HttpGet("resource")]
    [Authorize(Policy = Policies.CompanyStaff)]
    public ActionResult ByService([FromQuery] Guid ownerCompanyId) =>
        FromResult(currentUser.EnsureCanManageCompany(ownerCompanyId));

    /// <summary>List/report filter.</summary>
    [HttpGet("report")]
    [Authorize(Policy = Policies.Authenticated)]
    public ActionResult<object> Report([FromQuery] Guid? companyId)
    {
        var filter = currentUser.ResolveCompanyFilter(companyId);
        return filter.IsSuccess ? Ok(new { companyId = filter.Value }) : ToProblem(filter.Error);
    }

    /// <summary>Form 3: imperative check with IAuthorizationService.</summary>
    [HttpGet("imperative/{id:guid}")]
    [Authorize(Policy = Policies.Authenticated)]
    public async Task<IActionResult> Imperative(Guid id) =>
        (await authorization.AuthorizeAsync(User, id, CompanyScope.PolicyName)).Succeeded ? NoContent() : Forbid();
}
