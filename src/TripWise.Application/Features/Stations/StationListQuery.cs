using TripWise.Application.Common.Paging;

namespace TripWise.Application.Features.Stations;

/// <summary><c>GET /api/stations</c> sorgu parametreleri.</summary>
public sealed class StationListQuery : PageRequest
{
    /// <summary>Şehre göre süzer (tam eşleşme; büyük/küçük harf ve aksan duyarsız: "izmir" = "İzmir").</summary>
    public string? City { get; set; }

    /// <summary>Şehir ya da durak adında geçen metin.</summary>
    public string? Search { get; set; }
}
