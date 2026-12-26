using TripWise.Domain.Common;

namespace TripWise.Domain.Routes;

/// <summary>
/// A company's route: made up of ordered stops. The first stop is the origin, the last the destination;
/// <see cref="OriginStationId"/> and <see cref="DestinationStationId"/> are stored separately to speed up search.
/// </summary>
public sealed class Route : Entity
{
    private readonly List<RouteStop> _stops = [];

    private Route()
    {
    }

    private Route(Guid companyId, string code, string name, int distanceKm)
    {
        CompanyId = Guard.NotEmpty(companyId, nameof(companyId));
        Code = Guard.NotBlank(code, nameof(code)).ToUpperInvariant();
        Name = Guard.NotBlank(name, nameof(name));
        DistanceKm = distanceKm;
    }

    public Guid CompanyId { get; private set; }

    /// <summary>Short code unique within the company (e.g. "IZM-ANK").</summary>
    public string Code { get; private set; } = null!;

    public string Name { get; private set; } = null!;

    public Guid OriginStationId { get; private set; }

    public Station? OriginStation { get; private set; }

    public Guid DestinationStationId { get; private set; }

    public Station? DestinationStation { get; private set; }

    public int DistanceKm { get; private set; }

    public int DurationMinutes { get; private set; }

    public bool IsActive { get; private set; } = true;

    /// <summary>
    /// Optimistic concurrency stamp: SQL Server increments it itself every time the row changes. The admin screen sends
    /// the value it read back with the update; if someone else changed the row in between, the update is rejected with 409.
    /// </summary>
    public byte[] RowVersion { get; private set; } = [];

    public IReadOnlyCollection<RouteStop> Stops => _stops;

    /// <param name="stops">Ordered stops: (station id, minutes from departure). The first must be at minute 0.</param>
    public static Route Create(
        Guid companyId,
        string code,
        string name,
        int distanceKm,
        IReadOnlyList<(Guid StationId, int MinutesFromStart)> stops)
    {
        ArgumentNullException.ThrowIfNull(stops);

        if (distanceKm <= 0)
        {
            throw new DomainException("route_distance_invalid", "Mesafe pozitif olmalıdır.");
        }

        if (stops.Count < 2)
        {
            throw new DomainException("route_needs_two_stops", "Güzergâh en az iki durak içermelidir.");
        }

        if (stops[0].MinutesFromStart != 0)
        {
            throw new DomainException("route_first_stop_offset", "İlk durağın dakika farkı 0 olmalıdır.");
        }

        if (stops.Select(s => s.StationId).Distinct().Count() != stops.Count)
        {
            throw new DomainException("route_duplicate_station", "Aynı durak güzergâhta iki kez yer alamaz.");
        }

        for (var i = 1; i < stops.Count; i++)
        {
            if (stops[i].MinutesFromStart <= stops[i - 1].MinutesFromStart)
            {
                throw new DomainException("route_stops_not_increasing", "Durakların dakika farkı artan sırada olmalıdır.");
            }
        }

        var route = new Route(companyId, code, name, distanceKm);

        for (var i = 0; i < stops.Count; i++)
        {
            route._stops.Add(new RouteStop(route.Id, Guard.NotEmpty(stops[i].StationId, "stationId"), i + 1, stops[i].MinutesFromStart));
        }

        route.OriginStationId = stops[0].StationId;
        route.DestinationStationId = stops[^1].StationId;
        route.DurationMinutes = stops[^1].MinutesFromStart;
        return route;
    }

    /// <summary>Updates the name and distance. The stops do not change: the arrival times of scheduled trips depend on them.</summary>
    public void UpdateDetails(string name, int distanceKm)
    {
        if (distanceKm <= 0)
        {
            throw new DomainException("route_distance_invalid", "Mesafe pozitif olmalıdır.");
        }

        Name = Guard.NotBlank(name, nameof(name));
        DistanceKm = distanceKm;
    }

    public void Deactivate() => IsActive = false;

    public void Activate() => IsActive = true;
}
