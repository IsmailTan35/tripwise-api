using TripWise.Application.Common.Time;

namespace TripWise.Application.Features.Trips;

/// <summary>
/// Satışa açık kalkış aralığı: şu andan, bugünden itibaren 30. günün (Türkiye saati) sonuna kadar.
/// Kural politika belgesindedir ("Biletler en fazla 30 gün sonraki seferler için satılır"); bugün dahil 30 takvim
/// günü, seed'in ürettiği pencereyle aynıdır.
/// </summary>
public static class TripSalesWindow
{
    public const int HorizonDays = 30;

    /// <returns>[From, To): From = şimdi (kalkmış sefer satılmaz), To = ufkun bittiği an.</returns>
    public static (DateTime From, DateTime To) Current(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var horizonEnd = TurkeyTime.ToUtc(TurkeyTime.Today(timeProvider).AddDays(HorizonDays), TimeOnly.MinValue);
        return (now, horizonEnd);
    }
}
