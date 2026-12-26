using TripWise.Application.Common.Paging;
using TripWise.Application.Common.Results;

namespace TripWise.Application.Features.Users;

/// <summary>Admin'in kullanıcı yönetimi. Uygulaması Infrastructure'dadır (Identity'nin UserManager'ını kullanır).</summary>
public interface IUserAdminService
{
    Task<PagedResult<AdminUserDto>> ListAsync(UserListQuery query, CancellationToken cancellationToken);

    Task<Result<AdminUserDto>> GetByIdAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Kullanıcının rollerini verilen listeyle değiştirir. CompanyAdmin için firma bağı şarttır.</summary>
    Task<Result<AdminUserDto>> SetRolesAsync(Guid id, SetUserRolesRequest request, CancellationToken cancellationToken);

    /// <summary>Kullanıcıyı firmaya bağlar ve CompanyAdmin rolünü verir.</summary>
    Task<Result<AdminUserDto>> AssignCompanyAsync(Guid id, AssignCompanyRequest request, CancellationToken cancellationToken);

    /// <summary>Firma bağını ve CompanyAdmin rolünü kaldırır.</summary>
    Task<Result<AdminUserDto>> RemoveCompanyAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Hesabı devre dışı bırakır ve açık oturumlarını kapatır.</summary>
    Task<Result<AdminUserDto>> DisableAsync(Guid id, CancellationToken cancellationToken);

    Task<Result<AdminUserDto>> EnableAsync(Guid id, CancellationToken cancellationToken);
}
