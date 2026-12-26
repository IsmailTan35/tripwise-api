using TripWise.Domain.Common;

namespace TripWise.Domain.Companies;

/// <summary>A company's bus. Its seats are generated on creation according to its layout.</summary>
public sealed class Bus : Entity
{
    public const int MinRows = 4;
    public const int MaxRows = 20;

    private readonly List<Seat> _seats = [];
    private readonly List<Amenity> _amenities = [];

    private Bus()
    {
    }

    private Bus(Guid companyId, string plateNumber, string model, BusLayout layout)
    {
        CompanyId = Guard.NotEmpty(companyId, nameof(companyId));
        PlateNumber = Guard.NotBlank(plateNumber, nameof(plateNumber)).ToUpperInvariant();
        Model = Guard.NotBlank(model, nameof(model));
        Layout = layout;
    }

    public Guid CompanyId { get; private set; }

    public string PlateNumber { get; private set; } = null!;

    public string Model { get; private set; } = null!;

    public BusLayout Layout { get; private set; }

    public int SeatCount { get; private set; }

    public bool IsActive { get; private set; } = true;

    /// <summary>
    /// Optimistic concurrency stamp: SQL Server increments it itself every time the row changes. The admin screen sends
    /// the value it read back with the update; if someone else changed the row in between, the update is rejected with 409.
    /// </summary>
    public byte[] RowVersion { get; private set; } = [];

    public IReadOnlyCollection<Seat> Seats => _seats;

    public IReadOnlyCollection<Amenity> Amenities => _amenities;

    /// <summary>
    /// Creates the bus and its seats. 2+1: 3 seats per row (column 1 is single and window);
    /// 2+2: 4 seats per row (columns 1 and 4 are window).
    /// </summary>
    public static Bus Create(Guid companyId, string plateNumber, string model, BusLayout layout, int rows)
    {
        if (rows is < MinRows or > MaxRows)
        {
            throw new DomainException("bus_rows_out_of_range", $"Sıra sayısı {MinRows} ile {MaxRows} arasında olmalıdır.");
        }

        var bus = new Bus(companyId, plateNumber, model, layout);
        var seatsPerRow = layout == BusLayout.TwoPlusOne ? 3 : 4;
        var number = 1;

        for (var row = 1; row <= rows; row++)
        {
            for (var column = 1; column <= seatsPerRow; column++)
            {
                var isWindow = column == 1 || column == seatsPerRow;
                var isSingle = layout == BusLayout.TwoPlusOne && column == 1;
                bus._seats.Add(new Seat(bus.Id, number++, row, column, isWindow, isSingle));
            }
        }

        bus.SeatCount = bus._seats.Count;
        return bus;
    }

    /// <summary>Updates the plate and model. The layout and row count do not change: seats and past trips depend on them.</summary>
    public void UpdateDetails(string plateNumber, string model)
    {
        PlateNumber = Guard.NotBlank(plateNumber, nameof(plateNumber)).ToUpperInvariant();
        Model = Guard.NotBlank(model, nameof(model));
    }

    public void AddAmenity(Amenity amenity)
    {
        ArgumentNullException.ThrowIfNull(amenity);

        if (_amenities.All(a => a.Id != amenity.Id))
        {
            _amenities.Add(amenity);
        }
    }

    public void RemoveAmenity(Guid amenityId) => _amenities.RemoveAll(a => a.Id == amenityId);

    public void Deactivate() => IsActive = false;

    public void Activate() => IsActive = true;
}
