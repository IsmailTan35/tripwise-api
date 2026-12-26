using TripWise.Application.Common.Paging;

namespace TripWise.Application.Features.Routes;

/// <param name="RowVersion">Concurrency stamp (base64 in JSON); sent back unchanged on update.</param>
public sealed record RouteDto(
    Guid Id,
    Guid CompanyId,
    string CompanyName,
    string Code,
    string Name,
    string OriginCity,
    string DestinationCity,
    int DistanceKm,
    int DurationMinutes,
    bool IsActive,
    byte[] RowVersion);

public sealed record RouteStopDto(int Sequence, Guid StationId, string City, string StationName, int MinutesFromStart);

/// <summary>A single route, with its stops.</summary>
public sealed record RouteDetailDto(RouteDto Route, IReadOnlyList<RouteStopDto> Stops);

/// <summary>Query parameters of <c>GET /api/admin/routes</c>.</summary>
public sealed class RouteListQuery : PageRequest
{
    /// <summary>Optional for an Admin; a CompanyAdmin always sees their own company.</summary>
    public Guid? CompanyId { get; set; }

    /// <summary>Text contained in the code or the name.</summary>
    public string? Search { get; set; }
}

public sealed class RouteStopInput
{
    public Guid StationId { get; set; }

    /// <summary>Minutes from departure; 0 at the first stop, increasing at the following ones.</summary>
    public int MinutesFromStart { get; set; }
}

/// <summary>Body of <c>POST /api/admin/routes</c>.</summary>
public sealed class CreateRouteRequest
{
    public Guid CompanyId { get; set; }

    /// <summary>Short code unique within the company (e.g. <c>IZM-ANK</c>).</summary>
    public string? Code { get; set; }

    /// <summary>If left empty it becomes "Departure city - Arrival city".</summary>
    public string? Name { get; set; }

    public int DistanceKm { get; set; }

    /// <summary>Ordered stops: the first is the departure, the last the arrival. The duration is the last stop's minute value.</summary>
    public IReadOnlyList<RouteStopInput>? Stops { get; set; }
}

/// <summary>
/// Body of <c>PUT /api/admin/routes/{id}</c>. The code and the stops cannot be changed (the arrival times of scheduled
/// trips depend on the stops); for different stops a new route is added.
/// </summary>
public sealed class UpdateRouteRequest
{
    public string? Name { get; set; }

    public int DistanceKm { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>
    /// The <c>rowVersion</c> (base64) received when the record was read. Required; returns 409 if the record changed after that read.
    /// </summary>
    public byte[]? RowVersion { get; set; }
}
