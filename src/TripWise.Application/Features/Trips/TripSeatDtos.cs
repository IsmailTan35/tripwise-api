using TripWise.Domain.Trips;

namespace TripWise.Application.Features.Trips;

/// <summary>
/// Filters of <c>GET /api/trips/{id}/seats</c>. The assistant's <c>list_seats</c> tool uses the same class:
/// <c>window_only → WindowOnly</c>, <c>single_only → SingleOnly</c>; because the tool lists "free seats" it sets
/// <see cref="AvailableOnly"/> to <c>true</c>. The UI's seat map calls it without filters.
/// </summary>
public sealed class TripSeatFilter
{
    public bool WindowOnly { get; set; }

    public bool SingleOnly { get; set; }

    /// <summary>Only the seats available right now (free or with an expired hold).</summary>
    public bool AvailableOnly { get; set; }
}

/// <summary>A seat on a trip: the physical seat information + its status and price on this trip.</summary>
/// <param name="Status">Effective status: a seat whose hold has expired is returned as <c>Available</c>.</param>
public sealed record TripSeatDto(
    Guid TripSeatId,
    Guid SeatId,
    int Number,
    int Row,
    int Column,
    bool IsWindow,
    bool IsSingle,
    TripSeatStatus Status,
    decimal Price);
