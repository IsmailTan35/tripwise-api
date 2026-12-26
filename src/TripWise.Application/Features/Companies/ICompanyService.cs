using TripWise.Application.Common.Paging;

namespace TripWise.Application.Features.Companies;

public interface ICompanyService
{
    /// <summary>Etkin firmalar, ada göre sıralı.</summary>
    Task<PagedResult<CompanyDto>> ListAsync(CompanyListQuery query, CancellationToken cancellationToken);
}
