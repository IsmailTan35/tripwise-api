using TripWise.Application.Common.Paging;

namespace TripWise.Application.Features.Buses;

/// <param name="Layout">"2+1" ya da "2+2".</param>
/// <param name="RowVersion">Eşzamanlılık damgası (JSON'da base64); güncellemede aynen geri gönderilir.</param>
/// <param name="Amenities">Olanak kodları (<c>wifi</c>, <c>usb</c>...), koda göre sıralı.</param>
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

/// <summary><c>GET /api/admin/buses</c> sorgu parametreleri.</summary>
public sealed class BusListQuery : PageRequest
{
    /// <summary>Admin için isteğe bağlı; CompanyAdmin her zaman kendi firmasını görür.</summary>
    public Guid? CompanyId { get; set; }

    /// <summary>Plakada ya da modelde geçen metin.</summary>
    public string? Search { get; set; }
}

/// <summary><c>POST /api/admin/buses</c> gövdesi. Koltuklar düzen ve sıra sayısından üretilir.</summary>
public sealed class CreateBusRequest
{
    public Guid CompanyId { get; set; }

    public string? PlateNumber { get; set; }

    public string? Model { get; set; }

    /// <summary>"2+1" (sıra başına 3 koltuk, biri tekli) ya da "2+2" (sıra başına 4 koltuk).</summary>
    public string? Layout { get; set; }

    /// <summary>Sıra sayısı (4-20).</summary>
    public int Rows { get; set; }

    /// <summary>Olanak kodları; bilinmeyen kod 400 döner.</summary>
    public IReadOnlyList<string>? AmenityCodes { get; set; }
}

/// <summary>
/// <c>PUT /api/admin/buses/{id}</c> gövdesi. Düzen ve sıra sayısı değiştirilemez (koltuklar ve geçmiş seferler onlara
/// bağlıdır); farklı düzen için yeni otobüs eklenir.
/// </summary>
public sealed class UpdateBusRequest
{
    public string? PlateNumber { get; set; }

    public string? Model { get; set; }

    /// <summary>Otobüsün olanaklarının tam listesi (eksik olan kaldırılır).</summary>
    public IReadOnlyList<string>? AmenityCodes { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>
    /// Kaydı okurken gelen <c>rowVersion</c> (base64). Zorunludur; kayıt o okumadan sonra değiştiyse 409 döner.
    /// </summary>
    public byte[]? RowVersion { get; set; }
}
