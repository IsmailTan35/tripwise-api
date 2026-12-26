using TripWise.Application.Common.Results;
using TripWise.Application.Common.Security;
using TripWise.Application.Common.Time;

namespace TripWise.Application.Features.Reports;

internal sealed class RouteOccupancyReportService(IRouteOccupancyReportReader reader, ICurrentUser currentUser)
    : IRouteOccupancyReportService
{
    public async Task<Result<IReadOnlyList<RouteOccupancyRow>>> GetAsync(RouteOccupancyQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        if (query.From is not { } from || query.To is not { } to)
        {
            return AppError.Validation("report.dates_required", "Başlangıç ve bitiş tarihi zorunludur.");
        }

        var companyId = query.CompanyId;

        // Firma kapsamı: Admin dilediğini süzer; diğer herkes (CompanyAdmin) kendi firmasına sabitlenir.
        // Kapsam sorgu parametresinden değil, doğrulanmış belirteçteki company_id talebinden gelir.
        if (!currentUser.IsInRole(Roles.Admin))
        {
            if (currentUser.CompanyId is not { } ownCompanyId || (companyId is not null && companyId != ownCompanyId))
            {
                return ReportErrors.ForbiddenCompany();
            }

            companyId = ownCompanyId;
        }

        // Günler Türkiye saatiyle verilir; procedure UTC aralığı alır: [from 00:00, to+1 00:00).
        var fromUtc = TurkeyTime.DayRangeUtc(from).Start;
        var toUtc = TurkeyTime.DayRangeUtc(to).End;

        var rows = await reader.ReadAsync(fromUtc, toUtc, companyId, cancellationToken);
        return Result.Success(rows);
    }
}
