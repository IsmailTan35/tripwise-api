namespace TripWise.Application.Features.Reports;

/// <summary><c>GET /api/reports/route-occupancy</c> sorgu parametreleri.</summary>
public sealed class RouteOccupancyQuery
{
    /// <summary>İlk gün (dahil), Türkiye saatiyle <c>yyyy-MM-dd</c>. Seferler kalkış gününe göre sayılır.</summary>
    public DateOnly? From { get; set; }

    /// <summary>Son gün (dahil).</summary>
    public DateOnly? To { get; set; }

    /// <summary>Admin için isteğe bağlı süzgeç. CompanyAdmin her zaman kendi firmasını görür.</summary>
    public Guid? CompanyId { get; set; }
}
