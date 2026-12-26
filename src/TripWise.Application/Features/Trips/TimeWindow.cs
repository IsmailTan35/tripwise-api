using TripWise.Application.Common.Time;

namespace TripWise.Application.Features.Trips;

/// <summary>
/// Kalkış saatine göre zaman dilimi (Europe/Istanbul). Asistanın <c>search_trips</c> aracındaki
/// <c>time_window</c> ile aynı dört değer; sorgu dizgesinden büyük/küçük harf duyarsız bağlanır (<c>evening</c>).
/// </summary>
public enum TimeWindow
{
    /// <summary>00:00-05:59</summary>
    Night = 1,

    /// <summary>06:00-11:59</summary>
    Morning = 2,

    /// <summary>12:00-17:59</summary>
    Afternoon = 3,

    /// <summary>18:00-23:59</summary>
    Evening = 4,
}

public static class TimeWindowExtensions
{
    /// <summary>Dilimin Türkiye saatiyle başlangıç saati; her dilim 6 saattir.</summary>
    public static int StartHour(this TimeWindow window) => window switch
    {
        TimeWindow.Night => 0,
        TimeWindow.Morning => 6,
        TimeWindow.Afternoon => 12,
        TimeWindow.Evening => 18,
        _ => throw new ArgumentOutOfRangeException(nameof(window), window, "Bilinmeyen zaman dilimi."),
    };

    /// <summary>
    /// Verilen günde (Türkiye saati) dilimin UTC karşılığı: [Start, End). Süzgeç "saat" üzerinde bir fonksiyon
    /// (DATEPART) olarak değil, kalkış sütununda bir aralık olarak yazılır; böylece indeks kullanılabilir (sargable).
    /// </summary>
    public static (DateTime Start, DateTime End) RangeUtc(this TimeWindow window, DateOnly date)
    {
        var start = TurkeyTime.ToUtc(date, new TimeOnly(window.StartHour(), 0));
        return (start, start.AddHours(6));
    }
}
