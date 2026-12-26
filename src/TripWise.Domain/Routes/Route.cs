using TripWise.Domain.Common;

namespace TripWise.Domain.Routes;

/// <summary>
/// Bir firmanın güzergâhı: sıralı duraklardan oluşur. İlk durak kalkış, son durak varıştır;
/// <see cref="OriginStationId"/> ve <see cref="DestinationStationId"/> aramayı hızlandırmak için ayrıca tutulur.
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

    /// <summary>Firma içinde benzersiz kısa kod (ör. "IZM-ANK").</summary>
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
    /// İyimser eşzamanlılık damgası: SQL Server satır her değiştiğinde kendisi artırır. Yönetim ekranı okuduğu
    /// değeri güncellemeyle geri gönderir; arada başkası değiştirdiyse güncelleme 409 ile reddedilir.
    /// </summary>
    public byte[] RowVersion { get; private set; } = [];

    public IReadOnlyCollection<RouteStop> Stops => _stops;

    /// <param name="stops">Sıralı duraklar: (durak kimliği, kalkıştan itibaren dakika). İlki 0. dakikada olmalıdır.</param>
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

    /// <summary>Ad ve mesafeyi günceller. Duraklar değişmez: planlanmış seferlerin varış saatleri onlara bağlıdır.</summary>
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
