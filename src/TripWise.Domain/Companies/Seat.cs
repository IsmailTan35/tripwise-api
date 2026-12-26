using TripWise.Domain.Common;

namespace TripWise.Domain.Companies;

/// <summary>
/// A physical seat of the bus. Independent of trips; its state on a trip is held by <c>TripSeat</c>.
/// </summary>
public sealed class Seat : Entity
{
    private Seat()
    {
    }

    internal Seat(Guid busId, int number, int row, int column, bool isWindow, bool isSingle)
    {
        BusId = busId;
        Number = number;
        Row = row;
        Column = column;
        IsWindow = isWindow;
        IsSingle = isSingle;
    }

    public Guid BusId { get; private set; }

    /// <summary>The seat number the passenger sees (starts at 1).</summary>
    public int Number { get; private set; }

    public int Row { get; private set; }

    /// <summary>Position in the row, left to right, starting at 1.</summary>
    public int Column { get; private set; }

    public bool IsWindow { get; private set; }

    /// <summary>Is this the single seat in a 2+1 layout?</summary>
    public bool IsSingle { get; private set; }
}
