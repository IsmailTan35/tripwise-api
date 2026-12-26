using TripWise.Application.Common.Paging;

namespace TripWise.Application.Features.Companies;

public interface ICompanyService
{
    /// <summary>Active companies, ordered by name.</summary>
    Task<PagedResult<CompanyDto>> ListAsync(CompanyListQuery query, CancellationToken cancellationToken);
}
