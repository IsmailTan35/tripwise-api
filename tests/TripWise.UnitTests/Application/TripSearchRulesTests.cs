using TripWise.Application.Features.Buses;
using TripWise.Application.Features.Trips;
using TripWise.Domain.Companies;

namespace TripWise.UnitTests.Application;

/// <summary>The trip search rules that need no database: time window boundaries, sales horizon, validation.</summary>
public sealed class TripSearchRulesTests
{
    private static readonly DateOnly Day = new(2026, 12, 27);
    private readonly TripSearchQueryValidator _validator = new();

    [Theory]
    [InlineData(TimeWindow.Night, "2026-12-26T21:00:00Z", "2026-12-27T03:00:00Z")]
    [InlineData(TimeWindow.Morning, "2026-12-27T03:00:00Z", "2026-12-27T09:00:00Z")]
    [InlineData(TimeWindow.Afternoon, "2026-12-27T09:00:00Z", "2026-12-27T15:00:00Z")]
    [InlineData(TimeWindow.Evening, "2026-12-27T15:00:00Z", "2026-12-27T21:00:00Z")]
    public void Time_window_boundaries_follow_turkey_time_not_utc(TimeWindow window, string expectedStart, string expectedEnd)
    {
        // Türkiye UTC+3: the night of 27 December (00:00-05:59) starts at 26 December 21:00 in UTC.
        var (start, end) = window.RangeUtc(Day);

        Assert.Equal(Utc(expectedStart), start);
        Assert.Equal(Utc(expectedEnd), end);
        Assert.Equal(DateTimeKind.Utc, start.Kind);
    }

    [Fact]
    public void Four_windows_cover_the_day_without_gaps_or_overlap()
    {
        var ranges = new[] { TimeWindow.Night, TimeWindow.Morning, TimeWindow.Afternoon, TimeWindow.Evening }
            .Select(w => w.RangeUtc(Day))
            .ToList();

        for (var i = 1; i < ranges.Count; i++)
        {
            Assert.Equal(ranges[i - 1].End, ranges[i].Start);
        }

        Assert.Equal(TimeSpan.FromHours(24), ranges[^1].End - ranges[0].Start);
    }

    [Fact]
    public void Sales_window_starts_now_and_ends_after_thirty_turkey_days()
    {
        // 26 December 22:30 UTC = 27 December 01:30 Türkiye: "today" is 27 December.
        var clock = new FixedClock(new DateTimeOffset(2026, 12, 26, 22, 30, 0, TimeSpan.Zero));

        var (from, to) = TripSalesWindow.Current(clock);

        Assert.Equal(clock.GetUtcNow().UtcDateTime, from);

        // 27 December + 30 days = 26 January 00:00 Türkiye = 25 January 21:00 UTC.
        Assert.Equal(Utc("2027-01-25T21:00:00Z"), to);
    }

    [Fact]
    public void Valid_query_passes()
    {
        var result = _validator.Validate(new TripSearchQuery
        {
            Origin = "İzmir",
            Destination = "Ankara",
            Date = Day,
            TimeWindow = TimeWindow.Evening,
            MaxPrice = 500,
            Company = "bozkir",
        });

        Assert.True(result.IsValid);
    }

    [Fact]
    public void Origin_destination_and_date_are_required()
    {
        var result = _validator.Validate(new TripSearchQuery());

        Assert.Equal(
            ["Date", "Destination", "Origin"],
            result.Errors.Select(e => e.PropertyName).Distinct().Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-10)]
    public void Non_positive_max_price_is_rejected(int maxPrice)
    {
        var result = _validator.Validate(new TripSearchQuery { Origin = "a", Destination = "b", Date = Day, MaxPrice = maxPrice });

        Assert.Equal("MaxPrice", Assert.Single(result.Errors).PropertyName);
    }

    [Fact]
    public void Undefined_time_window_value_is_rejected()
    {
        var result = _validator.Validate(new TripSearchQuery { Origin = "a", Destination = "b", Date = Day, TimeWindow = (TimeWindow)9 });

        Assert.Equal("TimeWindow", Assert.Single(result.Errors).PropertyName);
    }

    [Theory]
    [InlineData("2+1", true, BusLayout.TwoPlusOne)]
    [InlineData("2+2", true, BusLayout.TwoPlusTwo)]
    [InlineData(" 2+2 ", true, BusLayout.TwoPlusTwo)]
    [InlineData("TwoPlusOne", false, default(BusLayout))]
    [InlineData(null, false, default(BusLayout))]
    public void Bus_layout_codes_round_trip(string? code, bool expectedOk, BusLayout expected)
    {
        var ok = BusLayoutCodes.TryParse(code, out var layout);

        Assert.Equal(expectedOk, ok);

        if (ok)
        {
            Assert.Equal(expected, layout);
            Assert.Equal(code!.Trim(), BusLayoutCodes.ToCode(layout));
        }
    }

    private static DateTime Utc(string iso) =>
        DateTime.Parse(iso, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind);

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
