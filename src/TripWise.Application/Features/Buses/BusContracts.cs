using TripWise.Application.Common.Paging;

namespace TripWise.Application.Features.Buses;

/// <param name="Layout">"2+1" or "2+2".</param>
/// <param name="RowVersion">Concurrency stamp (base64 in JSON); sent back unchanged on update.</param>
/// <param name="Amenities">Amenity codes (<c>wifi</c>, <c>usb</c>...), ordered by code.</param>
public sealed record BusDto(
    Guid Id,
    Guid CompanyId,
    string CompanyName,
    string PlateNumber,
    string Model,
    string Layout,
    int SeatCount,
    bool IsActive,
    IReadOnlyList<string> Amenities,
    byte[] RowVersion);

/// <summary>Query parameters of <c>GET /api/admin/buses</c>.</summary>
public sealed class BusListQuery : PageRequest
{
    /// <summary>Optional for an Admin; a CompanyAdmin always sees their own company.</summary>
    public Guid? CompanyId { get; set; }

    /// <summary>Text contained in the plate or the model.</summary>
    public string? Search { get; set; }
}

/// <summary>Body of <c>POST /api/admin/buses</c>. Seats are generated from the layout and the row count.</summary>
public sealed class CreateBusRequest
{
    public Guid CompanyId { get; set; }

    public string? PlateNumber { get; set; }

    public string? Model { get; set; }

    /// <summary>"2+1" (3 seats per row, one of them single) or "2+2" (4 seats per row).</summary>
    public string? Layout { get; set; }

    /// <summary>Number of rows (4-20).</summary>
    public int Rows { get; set; }

    /// <summary>Amenity codes; an unknown code returns 400.</summary>
    public IReadOnlyList<string>? AmenityCodes { get; set; }
}

/// <summary>
/// Body of <c>PUT /api/admin/buses/{id}</c>. The layout and row count cannot be changed (seats and past trips depend
/// on them); for a different layout a new bus is added.
/// </summary>
public sealed class UpdateBusRequest
{
    public string? PlateNumber { get; set; }

    public string? Model { get; set; }

    /// <summary>The full list of the bus's amenities (any that are missing are removed).</summary>
    public IReadOnlyList<string>? AmenityCodes { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>
    /// The <c>rowVersion</c> (base64) received when the record was read. Required; returns 409 if the record changed after that read.
    /// </summary>
    public byte[]? RowVersion { get; set; }
}
