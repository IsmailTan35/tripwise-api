using TripWise.Application.Common.Paging;
using TripWise.Application.Common.Results;

namespace TripWise.Application.Features.Users;

/// <summary>The Admin's user management. Its implementation is in Infrastructure (it uses Identity's UserManager).</summary>
public interface IUserAdminService
{
    Task<PagedResult<AdminUserDto>> ListAsync(UserListQuery query, CancellationToken cancellationToken);

    Task<Result<AdminUserDto>> GetByIdAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Replaces the user's roles with the given list. A company link is required for CompanyAdmin.</summary>
    Task<Result<AdminUserDto>> SetRolesAsync(Guid id, SetUserRolesRequest request, CancellationToken cancellationToken);

    /// <summary>Links the user to the company and grants the CompanyAdmin role.</summary>
    Task<Result<AdminUserDto>> AssignCompanyAsync(Guid id, AssignCompanyRequest request, CancellationToken cancellationToken);

    /// <summary>Removes the company link and the CompanyAdmin role.</summary>
    Task<Result<AdminUserDto>> RemoveCompanyAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Disables the account and closes its open sessions.</summary>
    Task<Result<AdminUserDto>> DisableAsync(Guid id, CancellationToken cancellationToken);

    Task<Result<AdminUserDto>> EnableAsync(Guid id, CancellationToken cancellationToken);
}
