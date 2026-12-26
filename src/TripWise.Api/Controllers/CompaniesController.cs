using Microsoft.AspNetCore.Mvc;
using TripWise.Api.Common;
using TripWise.Application.Common.Paging;
using TripWise.Application.Features.Companies;

namespace TripWise.Api.Controllers;

/// <summary>Companies (public).</summary>
[Route("api/companies")]
[Tags("Companies")]
public sealed class CompaniesController(ICompanyService companies) : ApiControllerBase
{
    /// <summary>Lists active companies. The <c>slug</c> field is used in the <c>company</c> filter of trip search.</summary>
    [HttpGet]
    [ProducesResponseType<PagedResult<CompanyDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<ActionResult<PagedResult<CompanyDto>>> List([FromQuery] CompanyListQuery query, CancellationToken cancellationToken) =>
        Ok(await companies.ListAsync(query, cancellationToken));
}
