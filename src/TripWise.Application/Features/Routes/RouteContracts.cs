using TripWise.Application.Common.Paging;

namespace TripWise.Application.Features.Routes;

/// <param name="RowVersion">Eşzamanlılık damgası (JSON'da base64); güncellemede aynen geri gönderilir.</param>
public sealed record RouteDto(
    Guid Id,
    Guid CompanyId,
    string CompanyName,
    string Code,
    string Name,
    string OriginCity,
    string DestinationCity,
    int DistanceKm,
    int DurationMinutes,
    bool IsActive,
    byte[] RowVersion);

public sealed record RouteStopDto(int Sequence, Guid StationId, string City, string StationName, int MinutesFromStart);

/// <summary>Tek güzergâh, duraklarıyla.</summary>
public sealed record RouteDetailDto(RouteDto Route, IReadOnlyList<RouteStopDto> Stops);

/// <summary><c>GET /api/admin/routes</c> sorgu parametreleri.</summary>
public sealed class RouteListQuery : PageRequest
{
    /// <summary>Admin için isteğe bağlı; CompanyAdmin her zaman kendi firmasını görür.</summary>
    public Guid? CompanyId { get; set; }

    /// <summary>Kodda ya da adda geçen metin.</summary>
    public string? Search { get; set; }
}

public sealed class RouteStopInput
{
    public Guid StationId { get; set; }

    /// <summary>Kalkıştan itibaren dakika; ilk durakta 0, sonrakilerde artan.</summary>
    public int MinutesFromStart { get; set; }
}

/// <summary><c>POST /api/admin/routes</c> gövdesi.</summary>
public sealed class CreateRouteRequest
{
    public Guid CompanyId { get; set; }

    /// <summary>Firma içinde benzersiz kısa kod (ör. <c>IZM-ANK</c>).</summary>
    public string? Code { get; set; }

    /// <summary>Boş bırakılırsa "Kalkış şehri - Varış şehri" olur.</summary>
    public string? Name { get; set; }

    public int DistanceKm { get; set; }

    /// <summary>Sıralı duraklar: ilki kalkış, sonuncusu varış. Süre son durağın dakikasıdır.</summary>
    public IReadOnlyList<RouteStopInput>? Stops { get; set; }
}

/// <summary>
/// <c>PUT /api/admin/routes/{id}</c> gövdesi. Kod ve duraklar değiştirilemez (planlanmış seferlerin varış saatleri
/// duraklara bağlıdır); farklı duraklar için yeni güzergâh eklenir.
/// </summary>
public sealed class UpdateRouteRequest
{
    public string? Name { get; set; }

    public int DistanceKm { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>
    /// Kaydı okurken gelen <c>rowVersion</c> (base64). Zorunludur; kayıt o okumadan sonra değiştiyse 409 döner.
    /// </summary>
    public byte[]? RowVersion { get; set; }
}
