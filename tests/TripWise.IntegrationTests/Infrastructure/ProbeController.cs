using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TripWise.Api.Common;
using TripWise.Application.Common.Results;
using TripWise.Application.Common.Security;
using TripWise.Domain.Common;

namespace TripWise.IntegrationTests.Infrastructure;

/// <summary>
/// Endpoints that exist only in the test assembly. For testing the shared infrastructure (JWT validation, policies, ICurrentUser,
/// error translation) without depending on a real feature.
/// </summary>
[Route("_probe")]
public sealed class ProbeController(ICurrentUser currentUser) : ApiControllerBase
{
    [HttpGet("whoami")]
    [Authorize(Policy = Policies.Authenticated)]
    public ActionResult<object> WhoAmI() => Ok(new
    {
        userId = currentUser.RequireUserId(),
        email = currentUser.Email,
        roles = currentUser.Roles,
        companyId = currentUser.CompanyId,
    });

    [HttpGet("admin")]
    [Authorize(Policy = Policies.AdminOnly)]
    public IActionResult AdminOnly() => NoContent();

    [HttpGet("companies/{companyId:guid}")]
    [Authorize(Policy = Policies.CompanyStaff)]
    public ActionResult ManageCompany(Guid companyId) =>
        FromResult(currentUser.CanManageCompany(companyId)
            ? Result.Success()
            : AppError.Forbidden("company.forbidden", "Bu firmanın kayıtlarını yönetemezsiniz."));

    [HttpGet("conflict")]
    public ActionResult Conflicting() => FromResult(Result.Failure(AppError.Conflict("probe.conflict", "Çakışma")));

    [HttpGet("domain-error")]
    public IActionResult DomainError() =>
        throw new DomainException("seat_not_available", $"Koltuk uygun değil: {Request.Path}");

    [HttpGet("crash")]
    public IActionResult Crash() =>
        throw new InvalidOperationException($"gizli iç ayrıntı: {Request.Path}");
}
