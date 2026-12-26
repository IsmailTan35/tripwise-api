using TripWise.Application.Common.Paging;
using TripWise.Domain.Trips;

namespace TripWise.Application.Features.Trips;

/// <summary>Yönetim ekranındaki sefer: güzergâh, otobüs, zamanlar, fiyat ve koltuk durumu sayıları.</summary>
/// <param name="RowVersion">Eşzamanlılık damgası (JSON'da base64); güncellemede aynen geri gönderilir.</param>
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

/// <summary><c>GET /api/admin/trips</c> sorgu parametreleri.</summary>
public sealed class AdminTripListQuery : PageRequest
{
    /// <summary>Admin için isteğe bağlı; CompanyAdmin her zaman kendi firmasını görür.</summary>
    public Guid? CompanyId { get; set; }

    public Guid? RouteId { get; set; }

    public Guid? BusId { get; set; }

    /// <summary>Kalkış günü alt sınırı (dahil), Türkiye saatiyle.</summary>
    public DateOnly? From { get; set; }

    /// <summary>Kalkış günü üst sınırı (dahil).</summary>
    public DateOnly? To { get; set; }

    public TripStatus? Status { get; set; }
}

/// <summary><c>POST /api/admin/trips</c> gövdesi. Varış, güzergâhın süresinden hesaplanır.</summary>
public sealed class CreateTripRequest
{
    public Guid RouteId { get; set; }

    public Guid BusId { get; set; }

    /// <summary>Kalkış anı; saat dilimi belirtilmelidir (<c>2026-12-27T17:30:00Z</c> ya da <c>...T20:30:00+03:00</c>).</summary>
    public DateTime DepartureAt { get; set; }

    public decimal BasePrice { get; set; }

    /// <summary>Tekli koltukların (2+1) taban fiyata eklenen farkı.</summary>
    public decimal SingleSeatSurcharge { get; set; }
}

/// <summary>
/// <c>PUT /api/admin/trips/{id}</c> gövdesi. Güzergâh ve otobüs değiştirilemez (koltuklar otobüse bağlıdır); yalnızca
/// planlı (Scheduled) sefer güncellenir. Fiyat farkı satılmamış koltuklara yansır.
/// </summary>
public sealed class UpdateTripRequest
{
    public DateTime DepartureAt { get; set; }

    public decimal BasePrice { get; set; }

    /// <summary>
    /// Kaydı okurken gelen <c>rowVersion</c> (base64). Zorunludur; kayıt o okumadan sonra değiştiyse 409 döner.
    /// </summary>
    public byte[]? RowVersion { get; set; }
}
