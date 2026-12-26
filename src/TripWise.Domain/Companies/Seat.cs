using TripWise.Domain.Common;

namespace TripWise.Domain.Companies;

/// <summary>
/// Otobüsün fiziksel koltuğu. Seferden bağımsızdır; bir seferdeki durumu <c>TripSeat</c> tutar.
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

    /// <summary>Yolcunun gördüğü koltuk numarası (1'den başlar).</summary>
    public int Number { get; private set; }

    public int Row { get; private set; }

    /// <summary>Sıradaki konum, soldan sağa 1'den başlar.</summary>
    public int Column { get; private set; }

    public bool IsWindow { get; private set; }

    /// <summary>2+1 düzenindeki tekli koltuk mu?</summary>
    public bool IsSingle { get; private set; }
}
