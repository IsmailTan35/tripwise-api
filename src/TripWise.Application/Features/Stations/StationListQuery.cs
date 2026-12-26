using TripWise.Application.Common.Paging;

namespace TripWise.Application.Features.Stations;

/// <summary>Query parameters of <c>GET /api/stations</c>.</summary>
public sealed class StationListQuery : PageRequest
{
    /// <summary>Filters by city (exact match; case and accent insensitive: "izmir" = "İzmir").</summary>
    public string? City { get; set; }

    /// <summary>Text contained in the city or the station name.</summary>
    public string? Search { get; set; }
}
