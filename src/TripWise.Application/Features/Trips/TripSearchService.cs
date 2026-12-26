using Microsoft.EntityFrameworkCore;
using TripWise.Application.Common.Paging;
using TripWise.Application.Common.Persistence;
using TripWise.Application.Common.Results;
using TripWise.Application.Features.Buses;
using TripWise.Domain.Companies;
using TripWise.Domain.Trips;

namespace TripWise.Application.Features.Trips;

/// <summary>
/// Sefer arama. Sorgu sayısı sonuç sayısından bağımsızdır; bir arama en çok dört SQL komutu çalıştırır:
/// (1) toplam sayı, (2) sayfadaki seferler, (3) o seferlerin boş koltuk sayıları (tek GROUP BY),
/// (4) o seferlerin otobüslerinin olanakları. Sefer başına ayrı sorgu (N+1) yoktur;
/// bunu <c>TripSearchQueryCountTests</c> komut sayarak kanıtlar.
/// </summary>
internal sealed class TripSearchService(IApplicationDbContext db, TimeProvider timeProvider) : ITripSearchService
{
    public async Task<PagedResult<TripSummaryDto>> SearchAsync(TripSearchQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var (salesFrom, salesTo) = TripSalesWindow.Current(timeProvider);

        if (query.Date is not { } date || string.IsNullOrWhiteSpace(query.Origin) || string.IsNullOrWhiteSpace(query.Destination))
        {
            return Empty(query);
        }

        // İstenen gün (ve varsa zaman dilimi) UTC aralığına çevrilir, sonra satış penceresiyle kesiştirilir.
        var (from, to) = query.TimeWindow is { } window ? window.RangeUtc(date) : Common.Time.TurkeyTime.DayRangeUtc(date);
        from = from > salesFrom ? from : salesFrom;
        to = to < salesTo ? to : salesTo;

        if (from >= to)
        {
            // Geçmiş gün ya da 30 günlük ufkun dışı: veritabanına hiç gitmeden boş sonuç.
            return Empty(query);
        }

        var origin = query.Origin.Trim();
        var destination = query.Destination.Trim();

        // Şehir karşılaştırması Stations.City sütununun collation'ı (Latin1_General_100_CI_AI) ile yapılır:
        // "izmir", "IZMIR" ve "İzmir" eşittir. Bu yüzden ToLower/Replace gibi indeksi kullanılamaz kılan
        // fonksiyonlar yazılmaz.
        var trips = db.Trips
            .AsNoTracking()
            .Where(t => t.Status == TripStatus.Scheduled && t.DepartureAt >= from && t.DepartureAt < to)
            .Where(t => t.Route!.OriginStation!.City == origin && t.Route.DestinationStation!.City == destination);

        if (query.MaxPrice is { } maxPrice)
        {
            trips = trips.Where(t => t.BasePrice <= maxPrice);
        }

        if (!string.IsNullOrWhiteSpace(query.Company))
        {
            var slug = query.Company.Trim().ToLowerInvariant();
            trips = trips.Where(t => t.Company!.Slug == slug);
        }

        // 1. komut: toplam sayı.
        var totalCount = await trips.CountAsync(cancellationToken);

        if (totalCount == 0)
        {
            return Empty(query);
        }

        // 2. komut: yalnızca istenen sayfa (OFFSET/FETCH veritabanında). Aynı anda kalkan seferlerin sırası
        // her çağrıda aynı kalsın diye Id ikinci sıralama anahtarıdır.
        var rows = await trips
            .OrderBy(t => t.DepartureAt)
            .ThenBy(t => t.Id)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .Select(TripRow.Projection)
            .ToListAsync(cancellationToken);

        var summaries = await ToSummariesAsync(rows, salesFrom, cancellationToken);
        return new PagedResult<TripSummaryDto>(summaries, query.Page, query.PageSize, totalCount);
    }

    public async Task<Result<TripDetailDto>> GetByIdAsync(Guid id, CancellationToken cancellationToken)
    {
        var row = await db.Trips
            .AsNoTracking()
            .Where(t => t.Id == id)
            .Select(TripRow.Projection)
            .FirstOrDefaultAsync(cancellationToken);

        if (row is null)
        {
            return TripErrors.NotFound(id);
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var summary = (await ToSummariesAsync([row], now, cancellationToken))[0];

        var stops = await db.RouteStops
            .AsNoTracking()
            .Where(s => s.RouteId == row.RouteId)
            .OrderBy(s => s.Sequence)
            .Select(s => new { s.Sequence, s.Station!.City, s.Station.Name, s.MinutesFromStart })
            .ToListAsync(cancellationToken);

        return new TripDetailDto
        {
            Id = summary.Id,
            Company = summary.Company,
            Origin = summary.Origin,
            Destination = summary.Destination,
            DepartureAt = summary.DepartureAt,
            ArrivalAt = summary.ArrivalAt,
            DurationMinutes = summary.DurationMinutes,
            Price = summary.Price,
            AvailableSeats = summary.AvailableSeats,
            AvailableWindowSeats = summary.AvailableWindowSeats,
            AvailableSingleSeats = summary.AvailableSingleSeats,
            TotalSeats = summary.TotalSeats,
            BusLayout = summary.BusLayout,
            Amenities = summary.Amenities,
            Status = row.Status,
            Stops = [.. stops.Select(s => new TripRouteStopDto(s.Sequence, s.City, s.Name, row.DepartureAt.AddMinutes(s.MinutesFromStart)))],
        };
    }

    /// <summary>
    /// Sayfadaki seferlere koltuk sayılarını ve olanakları ekler: sefer sayısı kaç olursa olsun iki komut.
    /// </summary>
    private async Task<List<TripSummaryDto>> ToSummariesAsync(List<TripRow> rows, DateTime utcNow, CancellationToken cancellationToken)
    {
        var tripIds = rows.Select(r => r.Id).ToList();
        var busIds = rows.Select(r => r.BusId).Distinct().ToList();

        // 3. komut: sayfadaki TÜM seferlerin boş koltuk sayıları tek sorguda. Önce gereken üç sütuna izdüşüm
        // (Seat'e JOIN), sonra TripId'ye göre gruplama; Count(koşul) SQL'de COUNT(CASE WHEN ... END) olur.
        var seatCounts = await db.TripSeats
            .AsNoTracking()
            .Where(s => tripIds.Contains(s.TripId))
            .Where(TripSeatAvailability.IsAvailableAt(utcNow))
            .Select(s => new { s.TripId, s.Seat!.IsWindow, s.Seat.IsSingle })
            .GroupBy(s => s.TripId)
            .Select(g => new
            {
                TripId = g.Key,
                Available = g.Count(),
                Window = g.Count(s => s.IsWindow),
                Single = g.Count(s => s.IsSingle),
            })
            .ToDictionaryAsync(c => c.TripId, cancellationToken);

        // 4. komut: sayfadaki otobüslerin olanakları (çoka-çok). Ana sorguya JOIN'lenseydi her sefer satırı
        // olanak sayısı kadar çoğalırdı; ayrı ve küçük bir sorgu daha ucuz.
        var amenities = await db.Buses
            .AsNoTracking()
            .Where(b => busIds.Contains(b.Id))
            .SelectMany(b => b.Amenities, (b, a) => new { BusId = b.Id, a.Code, a.Name })
            .ToListAsync(cancellationToken);

        // ToLookup: anahtar → değerler sözlüğü; olmayan anahtar için boş dizi döner (null denetimi gerekmez).
        var amenitiesByBus = amenities
            .OrderBy(a => a.Code, StringComparer.Ordinal)
            .ToLookup(a => a.BusId, a => a.Name);

        return [.. rows.Select(row =>
        {
            seatCounts.TryGetValue(row.Id, out var counts);

            return new TripSummaryDto
            {
                Id = row.Id,
                Company = new TripCompanyDto(row.CompanyId, row.CompanySlug, row.CompanyName),
                Origin = new TripStopDto(row.OriginCity, row.OriginStationName),
                Destination = new TripStopDto(row.DestinationCity, row.DestinationStationName),
                DepartureAt = row.DepartureAt,
                ArrivalAt = row.ArrivalAt,
                DurationMinutes = (int)(row.ArrivalAt - row.DepartureAt).TotalMinutes,
                Price = row.BasePrice,
                AvailableSeats = counts?.Available ?? 0,
                AvailableWindowSeats = counts?.Window ?? 0,
                AvailableSingleSeats = counts?.Single ?? 0,
                TotalSeats = row.SeatCount,
                BusLayout = BusLayoutCodes.ToCode(row.Layout),
                Amenities = [.. amenitiesByBus[row.BusId]],
            };
        })];
    }

    private static PagedResult<TripSummaryDto> Empty(TripSearchQuery query) => new([], query.Page, query.PageSize, 0);

    /// <summary>Tek SQL sorgusunda çekilen düz satır: sefer + firma + iki durak + otobüs sütunları.</summary>
    private sealed record TripRow(
        Guid Id,
        Guid RouteId,
        Guid BusId,
        Guid CompanyId,
        string CompanySlug,
        string CompanyName,
        string OriginCity,
        string OriginStationName,
        string DestinationCity,
        string DestinationStationName,
        DateTime DepartureAt,
        DateTime ArrivalAt,
        decimal BasePrice,
        TripStatus Status,
        BusLayout Layout,
        int SeatCount)
    {
        // Include ile varlıkları yüklemek yerine izdüşüm: EF gereken JOIN'leri kendisi kurar ve yalnızca bu
        // sütunları seçer (SELECT *, değişiklik izleme ve kullanılmayan sütunlar yok).
        public static readonly System.Linq.Expressions.Expression<Func<Trip, TripRow>> Projection = t => new TripRow(
            t.Id,
            t.RouteId,
            t.BusId,
            t.CompanyId,
            t.Company!.Slug,
            t.Company.Name,
            t.Route!.OriginStation!.City,
            t.Route.OriginStation.Name,
            t.Route.DestinationStation!.City,
            t.Route.DestinationStation.Name,
            t.DepartureAt,
            t.ArrivalAt,
            t.BasePrice,
            t.Status,
            t.Bus!.Layout,
            t.Bus.SeatCount);
    }
}
