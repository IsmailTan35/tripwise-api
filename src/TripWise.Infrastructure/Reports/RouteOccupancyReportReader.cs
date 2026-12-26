using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using TripWise.Application.Features.Reports;
using TripWise.Infrastructure.Persistence;

namespace TripWise.Infrastructure.Reports;

/// <summary>
/// <c>usp_GetRouteOccupancyReport</c> procedure'ünü çağırır. <c>SqlQueryRaw&lt;T&gt;</c>, DbContext'te tablosu
/// olmayan bir tipe (burada <see cref="RouteOccupancyRow"/>) sonuç kümesini sütun adlarıyla eşler.
/// </summary>
internal sealed class RouteOccupancyReportReader(TripWiseDbContext db) : IRouteOccupancyReportReader
{
    public async Task<IReadOnlyList<RouteOccupancyRow>> ReadAsync(DateTime fromUtc, DateTime toUtc, Guid? companyId, CancellationToken cancellationToken)
    {
        // Değerler SQL metnine gömülmez, parametre olarak gider (SQL injection'a kapalı). Türleri açıkça
        // verilir: null bir Guid'in türünü sürücü kendi başına bilemez.
        var from = new SqlParameter("@From", SqlDbType.DateTime2) { Value = fromUtc };
        var to = new SqlParameter("@To", SqlDbType.DateTime2) { Value = toUtc };
        var company = new SqlParameter("@CompanyId", SqlDbType.UniqueIdentifier) { Value = (object?)companyId ?? DBNull.Value };

        // EXEC üzerine LINQ (Where, OrderBy) eklenemez: EF onu alt sorguya saramaz. Süzme ve sıralama
        // procedure'ün içindedir; burada yalnızca listeye çevrilir.
        return await db.Database
            .SqlQueryRaw<RouteOccupancyRow>(
                "EXEC dbo.usp_GetRouteOccupancyReport @From = @From, @To = @To, @CompanyId = @CompanyId",
                from,
                to,
                company)
            .ToListAsync(cancellationToken);
    }
}
