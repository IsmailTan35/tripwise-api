using TripWise.Application.Common.Paging;
using TripWise.Application.Common.Results;

namespace TripWise.Application.Features.Companies;

/// <summary>Firma yönetimi. Admin tüm firmaları, CompanyAdmin yalnızca kendi firmasını görür ve günceller.</summary>
public interface IAdminCompanyService
{
    Task<Result<PagedResult<AdminCompanyDto>>> ListAsync(AdminCompanyListQuery query, CancellationToken cancellationToken);

    Task<Result<AdminCompanyDto>> GetByIdAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Yalnızca Admin (uç noktada politika ile sınırlanır).</summary>
    Task<Result<AdminCompanyDto>> CreateAsync(CreateCompanyRequest request, CancellationToken cancellationToken);

    Task<Result<AdminCompanyDto>> UpdateAsync(Guid id, UpdateCompanyRequest request, CancellationToken cancellationToken);

    /// <summary>Yalnızca Admin. Otobüsü, güzergâhı ya da kullanıcısı olan firma silinmez (409).</summary>
    Task<Result> DeleteAsync(Guid id, CancellationToken cancellationToken);
}
