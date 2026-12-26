using System.Data.Common;
using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using TripWise.Application.Common.Paging;
using TripWise.Application.Common.Persistence;
using TripWise.Application.Common.Results;
using TripWise.Application.Common.Security;
using TripWise.Domain.Companies;

namespace TripWise.Application.Features.Companies;

internal sealed class AdminCompanyService(IApplicationDbContext db, ICurrentUser currentUser) : IAdminCompanyService
{
    private static readonly Expression<Func<Company, AdminCompanyDto>> ToDto = c =>
        new AdminCompanyDto(c.Id, c.Slug, c.Name, c.SupportEmail, c.SupportPhone, c.IsActive, c.CreatedAt, c.RowVersion);

    // Aynı eşleme iki biçimde gerekir: sorgularda SQL'e çevrilecek ifade ağacı (ToDto), bellekteki varlık için
    // derlenmiş işlev (Map). Compile pahalıdır; bir kez yapılıp saklanır.
    private static readonly Func<Company, AdminCompanyDto> Map = ToDto.Compile();

    public async Task<Result<PagedResult<AdminCompanyDto>>> ListAsync(AdminCompanyListQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var scope = currentUser.ResolveCompanyFilter();

        if (scope.IsFailure)
        {
            return scope.Error;
        }

        var companies = db.Companies.AsNoTracking();

        if (scope.Value is { } companyId)
        {
            companies = companies.Where(c => c.Id == companyId);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var search = query.Search.Trim();
            companies = companies.Where(c => c.Name.Contains(search) || c.Slug.Contains(search));
        }

        return await companies.OrderBy(c => c.Name).Select(ToDto).ToPagedResultAsync(query, cancellationToken);
    }

    public async Task<Result<AdminCompanyDto>> GetByIdAsync(Guid id, CancellationToken cancellationToken)
    {
        if (currentUser.EnsureCanManageCompany(id) is { IsFailure: true } forbidden)
        {
            return forbidden.Error;
        }

        var company = await db.Companies.AsNoTracking().Where(c => c.Id == id).Select(ToDto).FirstOrDefaultAsync(cancellationToken);
        return company is null ? CompanyErrors.NotFound(id) : company;
    }

    public async Task<Result<AdminCompanyDto>> CreateAsync(CreateCompanyRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var slug = request.Slug!.Trim().ToLowerInvariant();

        if (await db.Companies.AnyAsync(c => c.Slug == slug, cancellationToken))
        {
            return CompanyErrors.SlugTaken(slug);
        }

        var company = new Company(request.Name!, slug, Normalize(request.SupportEmail), Normalize(request.SupportPhone));
        db.Companies.Add(company);
        await db.SaveChangesAsync(cancellationToken);

        return Map(company);
    }

    public async Task<Result<AdminCompanyDto>> UpdateAsync(Guid id, UpdateCompanyRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (currentUser.EnsureCanManageCompany(id) is { IsFailure: true } forbidden)
        {
            return forbidden.Error;
        }

        // Yazma yolunda varlık izlenerek (tracking) yüklenir: EF hangi sütunların değiştiğini kendisi bulur
        // ve yalnızca onlar için UPDATE üretir.
        var company = await db.Companies.FirstOrDefaultAsync(c => c.Id == id, cancellationToken);

        if (company is null)
        {
            return CompanyErrors.NotFound(id);
        }

        if (RowVersionGuard.Expect(db, company, c => c.RowVersion, request.RowVersion!) is { } conflict)
        {
            return conflict;
        }

        if (request.IsActive != company.IsActive)
        {
            if (!currentUser.IsInRole(Roles.Admin))
            {
                return CompanyErrors.OnlyAdminCanChangeStatus();
            }

            if (request.IsActive)
            {
                company.Activate();
            }
            else
            {
                company.Deactivate();
            }
        }

        company.Rename(request.Name!);
        company.UpdateContact(Normalize(request.SupportEmail), Normalize(request.SupportPhone));
        await db.SaveChangesAsync(cancellationToken);

        return Map(company);
    }

    public async Task<Result> DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        if (!await db.Companies.AnyAsync(c => c.Id == id, cancellationToken))
        {
            return CompanyErrors.NotFound(id);
        }

        try
        {
            // Koşul ve silme tek SQL ifadesinde: "önce bak, sonra sil" arasına başka bir işlem giremez.
            // ExecuteDeleteAsync varlığı belleğe yüklemeden doğrudan DELETE ... WHERE çalıştırır.
            var deleted = await db.Companies
                .Where(c => c.Id == id && !c.Buses.Any() && !db.Routes.Any(r => r.CompanyId == id))
                .ExecuteDeleteAsync(cancellationToken);

            return deleted == 1 ? Result.Success() : CompanyErrors.InUse();
        }
        catch (DbException)
        {
            // Firmaya bağlı kullanıcı varsa (AspNetUsers.CompanyId, Restrict) veritabanı silmeyi reddeder.
            return CompanyErrors.InUse();
        }
    }

    private static string? Normalize(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
