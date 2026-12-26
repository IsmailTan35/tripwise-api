namespace TripWise.Application.Features.Reports;

/// <summary>
/// The gateway that reads the report from the database. Its implementation is in Infrastructure because the stored procedure
/// call is SQL Server specific (EXEC, SqlParameter); the Application layer does not know the provider.
/// </summary>
public interface IRouteOccupancyReportReader
{
    /// <param name="fromUtc">Lower bound of departure (inclusive), UTC.</param>
    /// <param name="toUtc">Upper bound of departure (exclusive), UTC.</param>
    /// <param name="companyId">All companies if empty.</param>
    Task<IReadOnlyList<RouteOccupancyRow>> ReadAsync(DateTime fromUtc, DateTime toUtc, Guid? companyId, CancellationToken cancellationToken);
}
