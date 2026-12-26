using TripWise.Application.Common.Time;

namespace TripWise.Application.Features.Trips;

/// <summary>
/// The departure range open for sale: from now until the end of the 30th day counting from today (Turkey time).
/// The rule is in the policy document ("Biletler en fazla 30 gün sonraki seferler için satılır"); 30 calendar days
/// including today, the same as the window the seed produces.
/// </summary>
public static class TripSalesWindow
{
    public const int HorizonDays = 30;

    /// <returns>[From, To): From = now (a departed trip is not sold), To = the instant the horizon ends.</returns>
    public static (DateTime From, DateTime To) Current(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var horizonEnd = TurkeyTime.ToUtc(TurkeyTime.Today(timeProvider).AddDays(HorizonDays), TimeOnly.MinValue);
        return (now, horizonEnd);
    }
}
