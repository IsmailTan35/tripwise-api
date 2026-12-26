namespace TripWise.Application.Common.Time;

/// <summary>
/// Zamanlar UTC saklanır; kullanıcıya Europe/Istanbul gösterilir. Türkiye 2016'dan beri yaz saati
/// uygulamıyor, bu yüzden sabit +03:00 farkı kullanılır (konteynerde saat dilimi verisine bağımlılık olmaz).
/// </summary>
public static class TurkeyTime
{
    public static readonly TimeSpan Offset = TimeSpan.FromHours(3);

    public static DateTime ToLocal(DateTime utc) => DateTime.SpecifyKind(utc + Offset, DateTimeKind.Unspecified);

    /// <summary>Türkiye saatiyle verilen gün ve saati UTC'ye çevirir.</summary>
    public static DateTime ToUtc(DateOnly date, TimeOnly time) =>
        DateTime.SpecifyKind(date.ToDateTime(time) - Offset, DateTimeKind.Utc);

    /// <summary>Türkiye'de bugünün tarihi.</summary>
    public static DateOnly Today(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        return DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime + Offset);
    }

    /// <summary>Türkiye saatiyle bir günün UTC başlangıç ve bitiş anları: [Start, End).</summary>
    public static (DateTime Start, DateTime End) DayRangeUtc(DateOnly date)
    {
        var start = ToUtc(date, TimeOnly.MinValue);
        return (start, start.AddDays(1));
    }
}
