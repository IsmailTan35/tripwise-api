using TripWise.Domain.Trips;

namespace TripWise.Application.Features.Trips;

/// <summary>Seferin firması; arayüzdeki <c>Company</c> tipiyle aynı üç alan.</summary>
public sealed record TripCompanyDto(Guid Id, string Slug, string Name);

/// <summary>Kalkış ya da varış durağı.</summary>
public sealed record TripStopDto(string City, string StationName);

/// <summary>Güzergâh üzerindeki durak ve seferin oraya varış zamanı (UTC).</summary>
public sealed record TripRouteStopDto(int Sequence, string City, string StationName, DateTime ArrivalAt);

/// <summary>
/// Arama sonucundaki tek sefer. Koltuk sayıları "şu an alınabilir" koltukları sayar: boş olanlar ve tutma süresi
/// dolmuş olanlar. Asistan "en ucuz", "cam kenarı", "tekli koltuk" isteklerini bu alanlardan çözer.
/// </summary>
// Konumsal (parantezli) record yerine "required init" özellikler: 14 alanlı bir kurucu çağrısında sıra karışır;
// burada her alan adıyla atanır ve "required" eksik bırakılanı derleme hatası yapar.
public record TripSummaryDto
{
    public required Guid Id { get; init; }

    public required TripCompanyDto Company { get; init; }

    public required TripStopDto Origin { get; init; }

    public required TripStopDto Destination { get; init; }

    /// <summary>UTC. Arayüz Europe/Istanbul'a çevirerek gösterir.</summary>
    public required DateTime DepartureAt { get; init; }

    public required DateTime ArrivalAt { get; init; }

    public required int DurationMinutes { get; init; }

    /// <summary>Taban fiyat (TRY). Tekli koltuklar daha pahalı olabilir; kesin fiyat koltuk listesindedir.</summary>
    public required decimal Price { get; init; }

    public required int AvailableSeats { get; init; }

    public required int AvailableWindowSeats { get; init; }

    public required int AvailableSingleSeats { get; init; }

    public required int TotalSeats { get; init; }

    /// <summary>"2+1" ya da "2+2".</summary>
    public required string BusLayout { get; init; }

    /// <summary>Otobüsün olanaklarının adları ("Wi-Fi", "İkram"...).</summary>
    public required IReadOnlyList<string> Amenities { get; init; }
}

/// <summary>Sefer ayrıntısı: özet + durum + güzergâhın durakları.</summary>
public sealed record TripDetailDto : TripSummaryDto
{
    public required TripStatus Status { get; init; }

    public required IReadOnlyList<TripRouteStopDto> Stops { get; init; }
}
