using TripWise.Domain.Trips;

namespace TripWise.Application.Features.Trips;

/// <summary>
/// <c>GET /api/trips/{id}/seats</c> süzgeçleri. Asistanın <c>list_seats</c> aracı aynı sınıfı kullanır:
/// <c>window_only → WindowOnly</c>, <c>single_only → SingleOnly</c>; araç "boş koltukları" listelediği için
/// <see cref="AvailableOnly"/> değerini <c>true</c> verir. Arayüzün koltuk haritası süzgeçsiz çağırır.
/// </summary>
public sealed class TripSeatFilter
{
    public bool WindowOnly { get; set; }

    public bool SingleOnly { get; set; }

    /// <summary>Yalnızca şu an alınabilir koltuklar (boş ya da tutma süresi dolmuş).</summary>
    public bool AvailableOnly { get; set; }
}

/// <summary>Bir seferdeki koltuk: fiziksel koltuk bilgisi + bu seferdeki durumu ve fiyatı.</summary>
/// <param name="Status">Etkin durum: tutma süresi dolmuş koltuk <c>Available</c> olarak döner.</param>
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
