using TripWise.Domain.Trips;

namespace TripWise.Application.Features.Trips;

/// <summary>The trip's company; the same three fields as the <c>Company</c> type in the UI.</summary>
public sealed record TripCompanyDto(Guid Id, string Slug, string Name);

/// <summary>Departure or arrival station.</summary>
public sealed record TripStopDto(string City, string StationName);

/// <summary>A stop on the route and the trip's arrival time there (UTC).</summary>
public sealed record TripRouteStopDto(int Sequence, string City, string StationName, DateTime ArrivalAt);

/// <summary>
/// A single trip in the search result. The seat counts count the seats "available right now": the free ones and those
/// whose hold has expired. The assistant resolves "cheapest", "window seat", "single seat" requests from these fields.
/// </summary>
// "required init" properties instead of a positional (parenthesized) record: in a 14-field constructor call the order gets
// mixed up; here every field is assigned by name and "required" turns an omitted one into a compile error.
public record TripSummaryDto
{
    public required Guid Id { get; init; }

    public required TripCompanyDto Company { get; init; }

    public required TripStopDto Origin { get; init; }

    public required TripStopDto Destination { get; init; }

    /// <summary>UTC. The UI displays it converted to Europe/Istanbul.</summary>
    public required DateTime DepartureAt { get; init; }

    public required DateTime ArrivalAt { get; init; }

    public required int DurationMinutes { get; init; }

    /// <summary>Base price (TRY). Single seats may be more expensive; the exact price is in the seat list.</summary>
    public required decimal Price { get; init; }

    public required int AvailableSeats { get; init; }

    public required int AvailableWindowSeats { get; init; }

    public required int AvailableSingleSeats { get; init; }

    public required int TotalSeats { get; init; }

    /// <summary>"2+1" or "2+2".</summary>
    public required string BusLayout { get; init; }

    /// <summary>The names of the bus's amenities ("Wi-Fi", "İkram"...).</summary>
    public required IReadOnlyList<string> Amenities { get; init; }
}

/// <summary>Trip detail: summary + status + the route's stops.</summary>
public sealed record TripDetailDto : TripSummaryDto
{
    public required TripStatus Status { get; init; }

    public required IReadOnlyList<TripRouteStopDto> Stops { get; init; }
}
