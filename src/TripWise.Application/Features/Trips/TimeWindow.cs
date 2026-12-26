using TripWise.Application.Common.Time;

namespace TripWise.Application.Features.Trips;

/// <summary>
/// Time window by departure time (Europe/Istanbul). The same four values as <c>time_window</c> in the assistant's
/// <c>search_trips</c> tool; bound case-insensitively from the query string (<c>evening</c>).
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
    /// <summary>The window's start hour in Turkey time; each window is 6 hours.</summary>
    public static int StartHour(this TimeWindow window) => window switch
    {
        TimeWindow.Night => 0,
        TimeWindow.Morning => 6,
        TimeWindow.Afternoon => 12,
        TimeWindow.Evening => 18,
        _ => throw new ArgumentOutOfRangeException(nameof(window), window, "Bilinmeyen zaman dilimi."),
    };

    /// <summary>
    /// The UTC equivalent of the window on the given day (Turkey time): [Start, End). The filter is written not as a function
    /// on the "hour" (DATEPART) but as a range on the departure column; that way the index can be used (sargable).
    /// </summary>
    public static (DateTime Start, DateTime End) RangeUtc(this TimeWindow window, DateOnly date)
    {
        var start = TurkeyTime.ToUtc(date, new TimeOnly(window.StartHour(), 0));
        return (start, start.AddHours(6));
    }
}
