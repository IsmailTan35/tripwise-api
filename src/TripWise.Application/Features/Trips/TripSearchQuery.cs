using TripWise.Application.Common.Paging;

namespace TripWise.Application.Features.Trips;

/// <summary>
/// Query parameters of <c>GET /api/trips/search</c>. The assistant's <c>search_trips</c> tool fills the same class too:
/// <c>origin_city → Origin</c>, <c>destination_city → Destination</c>, <c>date → Date</c>,
/// <c>time_window → TimeWindow</c>, <c>max_price → MaxPrice</c>, <c>company → Company</c>.
/// </summary>
public sealed class TripSearchQuery : PageRequest
{
    /// <summary>Departure city, in its Turkish spelling ("İzmir"). Matching is case and accent insensitive.</summary>
    public string? Origin { get; set; }

    /// <summary>Arrival city.</summary>
    public string? Destination { get; set; }

    /// <summary>Departure day, in Turkey time (<c>yyyy-MM-dd</c>).</summary>
    // DateOnly: a date type that carries no time. Nullable with "?"; a missing parameter is caught in the validator.
    public DateOnly? Date { get; set; }

    /// <summary>Time window by departure time: night, morning, afternoon, evening.</summary>
    public TimeWindow? TimeWindow { get; set; }

    /// <summary>Upper bound of the base price (TRY); the bound itself is included (≤).</summary>
    public decimal? MaxPrice { get; set; }

    /// <summary>Company short name (slug): <c>poyraz</c>, <c>ege-yildizi</c>, <c>bozkir</c>.</summary>
    public string? Company { get; set; }
}
