using TripWise.Application.Common.Time;

namespace TripWise.UnitTests.Application;

public sealed class TurkeyTimeTests
{
    [Fact]
    public void ToUtc_subtracts_three_hours_and_marks_utc()
    {
        var utc = TurkeyTime.ToUtc(new DateOnly(2026, 12, 26), new TimeOnly(1, 30));

        Assert.Equal(new DateTime(2026, 12, 25, 22, 30, 0, DateTimeKind.Utc), utc);
        Assert.Equal(DateTimeKind.Utc, utc.Kind);
    }

    [Fact]
    public void DayRangeUtc_covers_exactly_one_local_day()
    {
        var (start, end) = TurkeyTime.DayRangeUtc(new DateOnly(2026, 12, 26));

        Assert.Equal(new DateTime(2026, 12, 25, 21, 0, 0, DateTimeKind.Utc), start);
        Assert.Equal(TimeSpan.FromDays(1), end - start);
    }
}
