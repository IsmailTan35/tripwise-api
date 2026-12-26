using TripWise.Application.Common.Paging;
using TripWise.Domain.Trips;

namespace TripWise.Application.Features.Trips;

/// <summary>A trip on the admin screen: route, bus, times, price and seat-status counts.</summary>
/// <param name="RowVersion">Concurrency stamp (base64 in JSON); sent back unchanged on update.</param>
public sealed record AdminTripDto(
    Guid Id,
    Guid CompanyId,
    string CompanyName,
    Guid RouteId,
    string RouteCode,
    string RouteName,
    Guid BusId,
    string PlateNumber,
    DateTime DepartureAt,
    DateTime ArrivalAt,
    decimal BasePrice,
    TripStatus Status,
    int TotalSeats,
    int SoldSeats,
    int HeldSeats,
    byte[] RowVersion);

/// <summary>Query parameters of <c>GET /api/admin/trips</c>.</summary>
public sealed class AdminTripListQuery : PageRequest
{
    /// <summary>Optional for an Admin; a CompanyAdmin always sees their own company.</summary>
    public Guid? CompanyId { get; set; }

    public Guid? RouteId { get; set; }

    public Guid? BusId { get; set; }

    /// <summary>Lower bound of the departure day (inclusive), in Turkey time.</summary>
    public DateOnly? From { get; set; }

    /// <summary>Upper bound of the departure day (inclusive).</summary>
    public DateOnly? To { get; set; }

    public TripStatus? Status { get; set; }
}

/// <summary>Body of <c>POST /api/admin/trips</c>. The arrival is computed from the route's duration.</summary>
public sealed class CreateTripRequest
{
    public Guid RouteId { get; set; }

    public Guid BusId { get; set; }

    /// <summary>Departure instant; the time zone must be specified (<c>2026-12-27T17:30:00Z</c> or <c>...T20:30:00+03:00</c>).</summary>
    public DateTime DepartureAt { get; set; }

    public decimal BasePrice { get; set; }

    /// <summary>The surcharge added to the base price for single seats (2+1).</summary>
    public decimal SingleSeatSurcharge { get; set; }
}

/// <summary>
/// Body of <c>PUT /api/admin/trips/{id}</c>. The route and the bus cannot be changed (the seats are tied to the bus); only
/// a planned (Scheduled) trip is updated. The price difference is applied to unsold seats.
/// </summary>
public sealed class UpdateTripRequest
{
    public DateTime DepartureAt { get; set; }

    public decimal BasePrice { get; set; }

    /// <summary>
    /// The <c>rowVersion</c> (base64) received when the record was read. Required; returns 409 if the record changed after that read.
    /// </summary>
    public byte[]? RowVersion { get; set; }
}
