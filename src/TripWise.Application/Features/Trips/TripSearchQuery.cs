using TripWise.Application.Common.Paging;

namespace TripWise.Application.Features.Trips;

/// <summary>
/// <c>GET /api/trips/search</c> sorgu parametreleri. Asistanın <c>search_trips</c> aracı da aynı sınıfı doldurur:
/// <c>origin_city → Origin</c>, <c>destination_city → Destination</c>, <c>date → Date</c>,
/// <c>time_window → TimeWindow</c>, <c>max_price → MaxPrice</c>, <c>company → Company</c>.
/// </summary>
public sealed class TripSearchQuery : PageRequest
{
    /// <summary>Kalkış şehri, Türkçe yazımıyla ("İzmir"). Eşleştirme büyük/küçük harf ve aksan duyarsızdır.</summary>
    public string? Origin { get; set; }

    /// <summary>Varış şehri.</summary>
    public string? Destination { get; set; }

    /// <summary>Kalkış günü, Türkiye saatiyle (<c>yyyy-MM-dd</c>).</summary>
    // DateOnly: saat taşımayan tarih tipi. "?" ile null olabilir; eksik parametre doğrulayıcıda yakalanır.
    public DateOnly? Date { get; set; }

    /// <summary>Kalkış saatine göre zaman dilimi: night, morning, afternoon, evening.</summary>
    public TimeWindow? TimeWindow { get; set; }

    /// <summary>Taban fiyat üst sınırı (TRY); sınır değeri dahildir (≤).</summary>
    public decimal? MaxPrice { get; set; }

    /// <summary>Firma kısa adı (slug): <c>poyraz</c>, <c>ege-yildizi</c>, <c>bozkir</c>.</summary>
    public string? Company { get; set; }
}
