using TripWise.Application.Common.Paging;
using TripWise.Application.Common.Results;

namespace TripWise.Application.Features.Companies;

/// <summary>Company management. An Admin sees and updates all companies, a CompanyAdmin only their own.</summary>
public interface IAdminCompanyService
{
    Task<Result<PagedResult<AdminCompanyDto>>> ListAsync(AdminCompanyListQuery query, CancellationToken cancellationToken);

    Task<Result<AdminCompanyDto>> GetByIdAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Admin only (restricted by a policy on the endpoint).</summary>
    Task<Result<AdminCompanyDto>> CreateAsync(CreateCompanyRequest request, CancellationToken cancellationToken);

    Task<Result<AdminCompanyDto>> UpdateAsync(Guid id, UpdateCompanyRequest request, CancellationToken cancellationToken);

    /// <summary>Admin only. A company that has buses, routes or users is not deleted (409).</summary>
    Task<Result> DeleteAsync(Guid id, CancellationToken cancellationToken);
}
