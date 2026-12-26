namespace TripWise.Application.Common.Time;

/// <summary>
/// Times are stored in UTC and shown to the user in Europe/Istanbul. Turkey has not observed daylight saving
/// time since 2016, so a fixed +03:00 offset is used (no dependency on time zone data in the container).
/// </summary>
public static class TurkeyTime
{
    public static readonly TimeSpan Offset = TimeSpan.FromHours(3);

    public static DateTime ToLocal(DateTime utc) => DateTime.SpecifyKind(utc + Offset, DateTimeKind.Unspecified);

    /// <summary>Converts a date and time given in Turkey time to UTC.</summary>
    public static DateTime ToUtc(DateOnly date, TimeOnly time) =>
        DateTime.SpecifyKind(date.ToDateTime(time) - Offset, DateTimeKind.Utc);

    /// <summary>Today's date in Turkey.</summary>
    public static DateOnly Today(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        return DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime + Offset);
    }

    /// <summary>The UTC start and end instants of a day in Turkey time: [Start, End).</summary>
    public static (DateTime Start, DateTime End) DayRangeUtc(DateOnly date)
    {
        var start = ToUtc(date, TimeOnly.MinValue);
        return (start, start.AddDays(1));
    }
}
