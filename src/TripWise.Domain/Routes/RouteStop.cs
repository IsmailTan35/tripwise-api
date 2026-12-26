using TripWise.Domain.Common;

namespace TripWise.Domain.Routes;

/// <summary>Güzergâh üzerindeki durak: sırası ve kalkıştan itibaren geçen dakika.</summary>
public sealed class RouteStop : Entity
{
    private RouteStop()
    {
    }

    internal RouteStop(Guid routeId, Guid stationId, int sequence, int minutesFromStart)
    {
        RouteId = routeId;
        StationId = stationId;
        Sequence = sequence;
        MinutesFromStart = minutesFromStart;
    }

    public Guid RouteId { get; private set; }

    public Guid StationId { get; private set; }

    public Station? Station { get; private set; }

    /// <summary>1'den başlayan sıra; 1 kalkış durağıdır.</summary>
    public int Sequence { get; private set; }

    public int MinutesFromStart { get; private set; }
}
