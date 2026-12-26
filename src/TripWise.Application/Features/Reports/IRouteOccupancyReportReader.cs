namespace TripWise.Application.Features.Reports;

/// <summary>
/// Raporu veritabanından okuyan kapı. Uygulaması Infrastructure'dadır çünkü stored procedure çağrısı SQL Server'a
/// özgüdür (EXEC, SqlParameter); Application katmanı sağlayıcıyı tanımaz.
/// </summary>
public interface IRouteOccupancyReportReader
{
    /// <param name="fromUtc">Kalkış alt sınırı (dahil), UTC.</param>
    /// <param name="toUtc">Kalkış üst sınırı (hariç), UTC.</param>
    /// <param name="companyId">Boşsa tüm firmalar.</param>
    Task<IReadOnlyList<RouteOccupancyRow>> ReadAsync(DateTime fromUtc, DateTime toUtc, Guid? companyId, CancellationToken cancellationToken);
}
