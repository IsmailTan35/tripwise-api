using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TripWise.Api.Common;
using TripWise.Application.Common.Security;

namespace TripWise.IntegrationTests.Auth;

/// <summary>
/// Yalnızca test derlemesinde bulunan uç noktalar: firma kapsamının üç kullanım biçimini (README'deki örnekler)
/// gerçek bir özelliğe bağımlı olmadan sınamak için.
/// </summary>
[Route("_probe/scope")]
public sealed class CompanyScopeProbeController(ICurrentUser currentUser, IAuthorizationService authorization) : ApiControllerBase
{
    /// <summary>1. biçim: firma kimliği yolda, tek satırlık politika.</summary>
    [HttpGet("companies/{companyId:guid}/buses")]
    [Authorize(Policy = CompanyScope.PolicyName)]
    public IActionResult ByRoute(Guid companyId) => Ok(new { companyId });

    /// <summary>Politika, yolunda companyId olmayan bir uç noktaya yazılırsa güvenli tarafta kalıp reddetmeli.</summary>
    [HttpGet("no-company-in-route")]
    [Authorize(Policy = CompanyScope.PolicyName)]
    public IActionResult WithoutRouteParameter() => NoContent();

    /// <summary>2. biçim: serviste, kaynak yüklendikten sonra (burada "kaynağın firması" sorgudan gelir).</summary>
    [HttpGet("resource")]
    [Authorize(Policy = Policies.CompanyStaff)]
    public ActionResult ByService([FromQuery] Guid ownerCompanyId) =>
        FromResult(currentUser.EnsureCanManageCompany(ownerCompanyId));

    /// <summary>Liste/rapor süzgeci.</summary>
    [HttpGet("report")]
    [Authorize(Policy = Policies.Authenticated)]
    public ActionResult<object> Report([FromQuery] Guid? companyId)
    {
        var filter = currentUser.ResolveCompanyFilter(companyId);
        return filter.IsSuccess ? Ok(new { companyId = filter.Value }) : ToProblem(filter.Error);
    }

    /// <summary>3. biçim: IAuthorizationService ile buyurgan (imperative) denetim.</summary>
    [HttpGet("imperative/{id:guid}")]
    [Authorize(Policy = Policies.Authenticated)]
    public async Task<IActionResult> Imperative(Guid id) =>
        (await authorization.AuthorizeAsync(User, id, CompanyScope.PolicyName)).Succeeded ? NoContent() : Forbid();
}
