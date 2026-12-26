using System.Globalization;
using TripWise.Application.Features.Trips;

namespace TripWise.UnitTests.Application;

/// <summary>The API accepts only <c>yyyy-MM-dd</c> dates; formats with an ambiguous day/month order are rejected.</summary>
public sealed class IsoDateTests
{
    [Theory]
    [InlineData("2027-01-02", 2027, 1, 2)]
    [InlineData("2026-12-31", 2026, 12, 31)]
    [InlineData("2028-02-29", 2028, 2, 29)] // leap year
    public void Accepts_iso_calendar_dates(string text, int year, int month, int day)
    {
        Assert.True(IsoDate.TryParse(text, out var date));
        Assert.Equal(new DateOnly(year, month, day), date);
        Assert.Equal(text, IsoDate.ToText(date));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("01.01.2027")]
    [InlineData("02.01.2027")]
    [InlineData("1/2/2027")]
    [InlineData("01/02/2027")]
    [InlineData("2027/01/02")]
    [InlineData("2027-1-2")]
    [InlineData("27-01-02")]
    [InlineData("20270102")]
    [InlineData("2027-02-30")] // not in the calendar
    [InlineData("2027-13-01")]
    [InlineData("2027-02-29")] // not a leap year
    [InlineData("2027-01-02T10:00:00")]
    [InlineData("2027-01-02T00:00:00Z")]
    [InlineData("2027-01-02 10:00")]
    [InlineData(" 2027-01-02")]
    [InlineData("2027-01-02 ")]
    [InlineData("yarin")]
    [InlineData("2 Ocak 2027")]
    public void Rejects_everything_else(string? text)
    {
        Assert.False(IsoDate.TryParse(text, out _));
    }

    [Theory]
    [InlineData("tr-TR")]
    [InlineData("en-US")]
    [InlineData("ar-SA")] // a culture whose default calendar is not Gregorian
    public void Result_does_not_depend_on_the_server_culture(string cultureName)
    {
        var previous = CultureInfo.CurrentCulture;

        try
        {
            // CurrentCulture is per thread; it returns to the old value when the test ends.
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);

            Assert.True(IsoDate.TryParse("2027-01-02", out var date));
            Assert.Equal(new DateOnly(2027, 1, 2), date);
            Assert.Equal("2027-01-02", IsoDate.ToText(date));
            Assert.False(IsoDate.TryParse("02.01.2027", out _));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }
}
