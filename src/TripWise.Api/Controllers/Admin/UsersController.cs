using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TripWise.Api.Common;
using TripWise.Application.Common.Paging;
using TripWise.Application.Common.Security;
using TripWise.Application.Features.Users;

namespace TripWise.Api.Controllers.Admin;

/// <summary>User management. Admin only.</summary>
// Because [Authorize] is on the class it applies to all actions: 401 without a token, 403 if the role is not Admin.
[Route("api/admin/users")]
[Tags("Admin: Users")]
[Authorize(Policy = Policies.AdminOnly)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
public sealed class UsersController(IUserAdminService users) : ApiControllerBase
{
    /// <summary>Lists users in pages; can be filtered by text, role, company and account status.</summary>
    [HttpGet]
    [ProducesResponseType<PagedResult<AdminUserDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<ActionResult<PagedResult<AdminUserDto>>> List([FromQuery] UserListQuery query, CancellationToken cancellationToken) =>
        Ok(await users.ListAsync(query, cancellationToken));

    [HttpGet("{id:guid}")]
    [ProducesResponseType<AdminUserDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<AdminUserDto>> GetById(Guid id, CancellationToken cancellationToken) =>
        FromResult(await users.GetByIdAsync(id, cancellationToken));

    /// <summary>Replaces the user's roles with the given list.</summary>
    [HttpPut("{id:guid}/roles")]
    [ProducesResponseType<AdminUserDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity, "application/problem+json")]
    public async Task<ActionResult<AdminUserDto>> SetRoles(Guid id, SetUserRolesRequest request, CancellationToken cancellationToken) =>
        FromResult(await users.SetRolesAsync(id, request, cancellationToken));

    /// <summary>Links the user to a company and makes them a CompanyAdmin.</summary>
    [HttpPut("{id:guid}/company")]
    [ProducesResponseType<AdminUserDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<AdminUserDto>> AssignCompany(Guid id, AssignCompanyRequest request, CancellationToken cancellationToken) =>
        FromResult(await users.AssignCompanyAsync(id, request, cancellationToken));

    /// <summary>Removes the company link and the CompanyAdmin role.</summary>
    [HttpDelete("{id:guid}/company")]
    [ProducesResponseType<AdminUserDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<AdminUserDto>> RemoveCompany(Guid id, CancellationToken cancellationToken) =>
        FromResult(await users.RemoveCompanyAsync(id, cancellationToken));

    /// <summary>Deactivates the account; the user cannot log in and their open sessions are closed.</summary>
    [HttpPost("{id:guid}/disable")]
    [ProducesResponseType<AdminUserDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity, "application/problem+json")]
    public async Task<ActionResult<AdminUserDto>> Disable(Guid id, CancellationToken cancellationToken) =>
        FromResult(await users.DisableAsync(id, cancellationToken));

    [HttpPost("{id:guid}/enable")]
    [ProducesResponseType<AdminUserDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<AdminUserDto>> Enable(Guid id, CancellationToken cancellationToken) =>
        FromResult(await users.EnableAsync(id, cancellationToken));
}
