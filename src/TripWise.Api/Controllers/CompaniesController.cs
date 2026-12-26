using Microsoft.AspNetCore.Mvc;
using TripWise.Api.Common;
using TripWise.Application.Common.Paging;
using TripWise.Application.Features.Companies;

namespace TripWise.Api.Controllers;

/// <summary>Firmalar (herkese açık).</summary>
[Route("api/companies")]
[Tags("Companies")]
public sealed class CompaniesController(ICompanyService companies) : ApiControllerBase
{
    /// <summary>Etkin firmaları listeler. <c>slug</c> alanı sefer aramadaki <c>company</c> süzgecinde kullanılır.</summary>
    [HttpGet]
    [ProducesResponseType<PagedResult<CompanyDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<ActionResult<PagedResult<CompanyDto>>> List([FromQuery] CompanyListQuery query, CancellationToken cancellationToken) =>
        Ok(await companies.ListAsync(query, cancellationToken));
}
