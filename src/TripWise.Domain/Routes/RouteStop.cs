using TripWise.Domain.Common;

namespace TripWise.Domain.Routes;

/// <summary>A stop on the route: its order and the minutes elapsed since departure.</summary>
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

    /// <summary>Order starting at 1; 1 is the departure stop.</summary>
    public int Sequence { get; private set; }

    public int MinutesFromStart { get; private set; }
}
