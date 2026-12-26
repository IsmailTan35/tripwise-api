namespace TripWise.Application.Features.Reports;

/// <summary>Query parameters of <c>GET /api/reports/route-occupancy</c>.</summary>
public sealed class RouteOccupancyQuery
{
    /// <summary>First day (inclusive), <c>yyyy-MM-dd</c> in Turkey time. Trips are counted by their departure day.</summary>
    public DateOnly? From { get; set; }

    /// <summary>Last day (inclusive).</summary>
    public DateOnly? To { get; set; }

    /// <summary>Optional filter for an Admin. A CompanyAdmin always sees their own company.</summary>
    public Guid? CompanyId { get; set; }
}
