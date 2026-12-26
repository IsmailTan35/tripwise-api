using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TripWise.Api.Common;
using TripWise.Application.Common.Paging;
using TripWise.Application.Common.Security;
using TripWise.Application.Features.Companies;

namespace TripWise.Api.Controllers;

/// <summary>Firma yönetimi. Admin tüm firmaları yönetir; CompanyAdmin yalnızca kendi firmasını görür ve günceller.</summary>
// Sınıftaki [Authorize] tüm action'lara uygulanır; action üzerindeki ikinci [Authorize] ek koşuldur (ikisi de sağlanmalı).
[Route("api/admin/companies")]
[Tags("Admin: Companies")]
[Authorize(Policy = Policies.CompanyStaff)]
public sealed class AdminCompaniesController(IAdminCompanyService companies) : ApiControllerBase
{
    [HttpGet]
    [ProducesResponseType<PagedResult<AdminCompanyDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<PagedResult<AdminCompanyDto>>> List([FromQuery] AdminCompanyListQuery query, CancellationToken cancellationToken) =>
        FromResult(await companies.ListAsync(query, cancellationToken));

    [HttpGet("{id:guid}")]
    [ProducesResponseType<AdminCompanyDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<AdminCompanyDto>> GetById(Guid id, CancellationToken cancellationToken) =>
        FromResult(await companies.GetByIdAsync(id, cancellationToken));

    /// <summary>Yeni firma ekler (yalnızca Admin).</summary>
    [HttpPost]
    [Authorize(Policy = Policies.AdminOnly)]
    [ProducesResponseType<AdminCompanyDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<ActionResult<AdminCompanyDto>> Create(CreateCompanyRequest request, CancellationToken cancellationToken)
    {
        var result = await companies.CreateAsync(request, cancellationToken);
        return result.IsSuccess ? CreatedAtAction(nameof(GetById), new { id = result.Value.Id }, result.Value) : ToProblem(result.Error);
    }

    [HttpPut("{id:guid}")]
    [ProducesResponseType<AdminCompanyDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<AdminCompanyDto>> Update(Guid id, UpdateCompanyRequest request, CancellationToken cancellationToken) =>
        FromResult(await companies.UpdateAsync(id, request, cancellationToken));

    /// <summary>Firmayı siler (yalnızca Admin). Otobüsü, güzergâhı ya da kullanıcısı varsa 409; pasife alınmalıdır.</summary>
    [HttpDelete("{id:guid}")]
    [Authorize(Policy = Policies.AdminOnly)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<ActionResult> Delete(Guid id, CancellationToken cancellationToken) =>
        FromResult(await companies.DeleteAsync(id, cancellationToken));
}
