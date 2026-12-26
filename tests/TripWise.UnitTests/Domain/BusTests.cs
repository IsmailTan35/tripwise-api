using TripWise.Domain.Common;
using TripWise.Domain.Companies;

namespace TripWise.UnitTests.Domain;

public sealed class BusTests
{
    [Fact]
    public void Create_two_plus_one_generates_three_seats_per_row_with_one_single()
    {
        var bus = Bus.Create(Guid.NewGuid(), "34 abc 01", "Travego", BusLayout.TwoPlusOne, rows: 12);

        Assert.Equal(36, bus.SeatCount);
        Assert.Equal("34 ABC 01", bus.PlateNumber);
        Assert.Equal(Enumerable.Range(1, 36), bus.Seats.Select(s => s.Number));

        // Every row has exactly one single seat, and that seat is a window seat.
        Assert.Equal(12, bus.Seats.Count(s => s.IsSingle));
        Assert.All(bus.Seats.Where(s => s.IsSingle), seat => Assert.True(seat is { Column: 1, IsWindow: true }));

        // Two window seats per row (columns 1 and 3), one aisle.
        Assert.Equal(24, bus.Seats.Count(s => s.IsWindow));
    }

    [Fact]
    public void Create_two_plus_two_generates_four_seats_per_row_without_singles()
    {
        var bus = Bus.Create(Guid.NewGuid(), "42 BZK 301", "Kent", BusLayout.TwoPlusTwo, rows: 12);

        Assert.Equal(48, bus.SeatCount);
        Assert.DoesNotContain(bus.Seats, s => s.IsSingle);
        Assert.Equal(24, bus.Seats.Count(s => s.IsWindow));
        Assert.All(bus.Seats, seat => Assert.Equal(bus.Id, seat.BusId));
    }

    [Theory]
    [InlineData(3)]
    [InlineData(21)]
    public void Create_rejects_row_count_out_of_range(int rows)
    {
        var exception = Assert.Throws<DomainException>(() => Bus.Create(Guid.NewGuid(), "34 X 1", "M", BusLayout.TwoPlusTwo, rows));

        Assert.Equal("bus_rows_out_of_range", exception.Code);
    }

    [Fact]
    public void AddAmenity_ignores_duplicates()
    {
        var bus = Bus.Create(Guid.NewGuid(), "34 X 1", "M", BusLayout.TwoPlusTwo, 10);
        var wifi = new Amenity("WiFi", "Wi-Fi");

        bus.AddAmenity(wifi);
        bus.AddAmenity(wifi);

        Assert.Single(bus.Amenities);
        Assert.Equal("wifi", wifi.Code);
    }
}
