namespace TripWise.Application.Features.Reports;

/// <summary>
/// Doluluk raporunun tek satırı: bir firmanın bir güzergâhı. Alan adları <c>usp_GetRouteOccupancyReport</c>
/// sonuç kümesinin sütun adlarıyla aynıdır; EF Core satırları bu adlarla eşler.
/// </summary>
public sealed record RouteOccupancyRow
{
    public Guid RouteId { get; init; }

    public string RouteCode { get; init; } = null!;

    public string RouteName { get; init; } = null!;

    public string OriginCity { get; init; } = null!;

    public string DestinationCity { get; init; } = null!;

    public Guid CompanyId { get; init; }

    public string CompanyName { get; init; } = null!;

    /// <summary>İptal edilmemiş sefer sayısı.</summary>
    public int TripCount { get; init; }

    public int TotalSeats { get; init; }

    public int SoldSeats { get; init; }

    /// <summary>Satılan / toplam koltuk; 0 ile 1 arasında, dört ondalık basamak.</summary>
    public decimal OccupancyRate { get; init; }

    /// <summary>Satılmış koltukların fiyat toplamı (TRY).</summary>
    public decimal Revenue { get; init; }
}
