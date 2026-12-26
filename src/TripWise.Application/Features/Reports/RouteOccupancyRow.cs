namespace TripWise.Application.Features.Reports;

/// <summary>
/// One row of the occupancy report: one route of one company. The field names are the same as the column names of the
/// <c>usp_GetRouteOccupancyReport</c> result set; EF Core maps the rows by these names.
/// </summary>
public sealed record RouteOccupancyRow
{
    public Guid RouteId { get; init; }

    public string RouteCode { get; init; } = null!;

    public string RouteName { get; init; } = null!;

    public string OriginCity { get; init; } = null!;

    public string DestinationCity { get; init; } = null!;

    public Guid CompanyId { get; init; }

    public string CompanyName { get; init; } = null!;

    /// <summary>Number of trips that are not cancelled.</summary>
    public int TripCount { get; init; }

    public int TotalSeats { get; init; }

    public int SoldSeats { get; init; }

    /// <summary>Sold / total seats; between 0 and 1, four decimal places.</summary>
    public decimal OccupancyRate { get; init; }

    /// <summary>Sum of the prices of the sold seats (TRY).</summary>
    public decimal Revenue { get; init; }
}
