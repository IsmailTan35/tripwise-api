using Microsoft.EntityFrameworkCore;
using TripWise.Application.Common.Paging;
using TripWise.Application.Common.Persistence;

namespace TripWise.Application.Features.Companies;

internal sealed class CompanyService(IApplicationDbContext db) : ICompanyService
{
    public Task<PagedResult<CompanyDto>> ListAsync(CompanyListQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        return db.Companies
            .AsNoTracking()
            .Where(c => c.IsActive)
            .OrderBy(c => c.Name)
            .Select(c => new CompanyDto(c.Id, c.Slug, c.Name))
            .ToPagedResultAsync(query, cancellationToken);
    }
}
