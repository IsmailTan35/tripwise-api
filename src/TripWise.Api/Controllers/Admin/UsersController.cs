using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TripWise.Api.Common;
using TripWise.Application.Common.Paging;
using TripWise.Application.Common.Security;
using TripWise.Application.Features.Users;

namespace TripWise.Api.Controllers.Admin;

/// <summary>Kullanıcı yönetimi. Yalnızca Admin.</summary>
// [Authorize] sınıfa yazıldığı için tüm action'lara uygulanır: belirteç yoksa 401, rol Admin değilse 403.
[Route("api/admin/users")]
[Tags("Admin: Users")]
[Authorize(Policy = Policies.AdminOnly)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
public sealed class UsersController(IUserAdminService users) : ApiControllerBase
{
    /// <summary>Kullanıcıları sayfalı listeler; metne, role, firmaya ve hesap durumuna göre süzülebilir.</summary>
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

    /// <summary>Kullanıcının rollerini verilen listeyle değiştirir.</summary>
    [HttpPut("{id:guid}/roles")]
    [ProducesResponseType<AdminUserDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity, "application/problem+json")]
    public async Task<ActionResult<AdminUserDto>> SetRoles(Guid id, SetUserRolesRequest request, CancellationToken cancellationToken) =>
        FromResult(await users.SetRolesAsync(id, request, cancellationToken));

    /// <summary>Kullanıcıyı firmaya bağlar ve CompanyAdmin yapar.</summary>
    [HttpPut("{id:guid}/company")]
    [ProducesResponseType<AdminUserDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<AdminUserDto>> AssignCompany(Guid id, AssignCompanyRequest request, CancellationToken cancellationToken) =>
        FromResult(await users.AssignCompanyAsync(id, request, cancellationToken));

    /// <summary>Firma bağını ve CompanyAdmin rolünü kaldırır.</summary>
    [HttpDelete("{id:guid}/company")]
    [ProducesResponseType<AdminUserDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<AdminUserDto>> RemoveCompany(Guid id, CancellationToken cancellationToken) =>
        FromResult(await users.RemoveCompanyAsync(id, cancellationToken));

    /// <summary>Hesabı devre dışı bırakır; kullanıcı giriş yapamaz, açık oturumları kapanır.</summary>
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
