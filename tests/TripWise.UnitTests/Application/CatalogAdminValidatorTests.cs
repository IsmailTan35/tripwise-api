using TripWise.Application.Features.Buses;
using TripWise.Application.Features.Companies;
using TripWise.Application.Features.Reports;
using TripWise.Application.Features.Routes;
using TripWise.Application.Features.Trips;

namespace TripWise.UnitTests.Application;

public sealed class CatalogAdminValidatorTests
{
    private static readonly DateTime Departure = new(2026, 12, 28, 17, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData("ege-yildizi", true)]
    [InlineData("poyraz2", true)]
    [InlineData("Ege-Yildizi", false)]
    [InlineData("ege yıldızı", false)]
    [InlineData("-ege", false)]
    [InlineData("ege--yildizi", false)]
    [InlineData("", false)]
    public void Company_slug_allows_lowercase_letters_digits_and_single_dashes(string slug, bool valid)
    {
        var result = new CreateCompanyRequestValidator().Validate(new CreateCompanyRequest { Name = "Firma", Slug = slug });

        Assert.Equal(valid, result.IsValid);
    }

    [Fact]
    public void Company_contact_fields_are_optional_but_email_must_be_well_formed()
    {
        var validator = new UpdateCompanyRequestValidator();

        Assert.True(validator.Validate(new UpdateCompanyRequest { Name = "Firma", RowVersion = new byte[8] }).IsValid);
        Assert.False(validator.Validate(new UpdateCompanyRequest { Name = "Firma", SupportEmail = "eposta-degil", RowVersion = new byte[8] }).IsValid);
        Assert.False(validator.Validate(new UpdateCompanyRequest { Name = " ", RowVersion = new byte[8] }).IsValid);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData(0, false)]
    [InlineData(3, false)]
    [InlineData(8, true)]
    public void Update_requires_an_eight_byte_row_version(int? length, bool expected)
    {
        // rowversion is always 8 bytes in SQL Server; a missing or malformed value is rejected before reaching the database.
        var rowVersion = length is { } bytes ? new byte[bytes] : null;

        var results = new[]
        {
            new UpdateCompanyRequestValidator().Validate(new UpdateCompanyRequest { Name = "Firma", RowVersion = rowVersion }),
            new UpdateBusRequestValidator().Validate(new UpdateBusRequest { PlateNumber = "34 ABC 123", Model = "Model", RowVersion = rowVersion }),
            new UpdateRouteRequestValidator().Validate(new UpdateRouteRequest { Name = "Hat", DistanceKm = 100, RowVersion = rowVersion }),
            new UpdateTripRequestValidator().Validate(new UpdateTripRequest { DepartureAt = DateTime.UtcNow.AddDays(1), BasePrice = 400, RowVersion = rowVersion }),
        };

        Assert.All(results, result => Assert.Equal(expected, result.IsValid));

        if (!expected)
        {
            Assert.All(results, result => Assert.Contains(result.Errors, e => e.PropertyName == "RowVersion"));
        }
    }

    [Theory]
    [InlineData("2+1", 12, true)]
    [InlineData("2+2", 4, true)]
    [InlineData("3+0", 12, false)]
    [InlineData("2+1", 3, false)]
    [InlineData("2+1", 21, false)]
    public void Bus_layout_and_rows_are_validated(string layout, int rows, bool valid)
    {
        var result = new CreateBusRequestValidator().Validate(new CreateBusRequest
        {
            CompanyId = Guid.NewGuid(),
            PlateNumber = "35 ABC 01",
            Model = "Test",
            Layout = layout,
            Rows = rows,
            AmenityCodes = ["wifi"],
        });

        Assert.Equal(valid, result.IsValid);
    }

    [Fact]
    public void Route_needs_two_stops_starting_at_zero_with_increasing_minutes_and_distinct_stations()
    {
        var validator = new CreateRouteRequestValidator();
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();

        Assert.True(validator.Validate(Route((a, 0), (b, 120))).IsValid);
        Assert.False(validator.Validate(Route((a, 0))).IsValid);
        Assert.False(validator.Validate(Route((a, 10), (b, 120))).IsValid);
        Assert.False(validator.Validate(Route((a, 0), (b, 0))).IsValid);
        Assert.False(validator.Validate(Route((a, 0), (a, 120))).IsValid);
        Assert.False(validator.Validate(new CreateRouteRequest { CompanyId = Guid.NewGuid(), Code = "X-Y", DistanceKm = 10 }).IsValid);
    }

    [Fact]
    public void Trip_departure_must_carry_a_time_zone()
    {
        var validator = new CreateTripRequestValidator();
        var request = new CreateTripRequest { RouteId = Guid.NewGuid(), BusId = Guid.NewGuid(), DepartureAt = Departure, BasePrice = 400 };

        Assert.True(validator.Validate(request).IsValid);

        // "2026-12-28T20:00:00" (no Z or +03:00) → Kind = Unspecified: the time zone is unknown.
        request.DepartureAt = DateTime.SpecifyKind(Departure, DateTimeKind.Unspecified);
        Assert.Equal("DepartureAt", Assert.Single(validator.Validate(request).Errors).PropertyName);
    }

    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(-5, 0, false)]
    [InlineData(400, -1, false)]
    [InlineData(400, 120, true)]
    public void Trip_prices_are_validated(int basePrice, int surcharge, bool valid)
    {
        var result = new CreateTripRequestValidator().Validate(new CreateTripRequest
        {
            RouteId = Guid.NewGuid(),
            BusId = Guid.NewGuid(),
            DepartureAt = Departure,
            BasePrice = basePrice,
            SingleSeatSurcharge = surcharge,
        });

        Assert.Equal(valid, result.IsValid);
    }

    [Fact]
    public void Report_range_requires_both_dates_in_order_and_at_most_a_year()
    {
        var validator = new RouteOccupancyQueryValidator();
        var from = new DateOnly(2026, 12, 1);

        Assert.True(validator.Validate(new RouteOccupancyQuery { From = from, To = from }).IsValid);
        Assert.True(validator.Validate(new RouteOccupancyQuery { From = from, To = from.AddDays(365) }).IsValid);
        Assert.False(validator.Validate(new RouteOccupancyQuery { From = from, To = from.AddDays(366) }).IsValid);
        Assert.False(validator.Validate(new RouteOccupancyQuery { From = from, To = from.AddDays(-1) }).IsValid);
        Assert.False(validator.Validate(new RouteOccupancyQuery { From = from }).IsValid);
        Assert.False(validator.Validate(new RouteOccupancyQuery()).IsValid);
    }

    private static CreateRouteRequest Route(params (Guid StationId, int Minutes)[] stops) => new()
    {
        CompanyId = Guid.NewGuid(),
        Code = "X-Y",
        DistanceKm = 100,
        Stops = [.. stops.Select(s => new RouteStopInput { StationId = s.StationId, MinutesFromStart = s.Minutes })],
    };
}
