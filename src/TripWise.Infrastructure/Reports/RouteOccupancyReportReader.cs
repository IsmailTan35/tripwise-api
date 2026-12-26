using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using TripWise.Application.Features.Reports;
using TripWise.Infrastructure.Persistence;

namespace TripWise.Infrastructure.Reports;

/// <summary>
/// Calls the <c>usp_GetRouteOccupancyReport</c> procedure. <c>SqlQueryRaw&lt;T&gt;</c> maps the result set by column
/// name to a type that has no table in the DbContext (here <see cref="RouteOccupancyRow"/>).
/// </summary>
internal sealed class RouteOccupancyReportReader(TripWiseDbContext db) : IRouteOccupancyReportReader
{
    public async Task<IReadOnlyList<RouteOccupancyRow>> ReadAsync(DateTime fromUtc, DateTime toUtc, Guid? companyId, CancellationToken cancellationToken)
    {
        // Values are not embedded in the SQL text, they are sent as parameters (closed to SQL injection). Their types
        // are given explicitly: the driver cannot know the type of a null Guid by itself.
        var from = new SqlParameter("@From", SqlDbType.DateTime2) { Value = fromUtc };
        var to = new SqlParameter("@To", SqlDbType.DateTime2) { Value = toUtc };
        var company = new SqlParameter("@CompanyId", SqlDbType.UniqueIdentifier) { Value = (object?)companyId ?? DBNull.Value };

        // LINQ (Where, OrderBy) cannot be composed on top of EXEC: EF cannot wrap it in a subquery. Filtering and
        // sorting live inside the procedure; here the result is only turned into a list.
        return await db.Database
            .SqlQueryRaw<RouteOccupancyRow>(
                "EXEC dbo.usp_GetRouteOccupancyReport @From = @From, @To = @To, @CompanyId = @CompanyId",
                from,
                to,
                company)
            .ToListAsync(cancellationToken);
    }
}
