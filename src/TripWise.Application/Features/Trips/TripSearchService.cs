using Microsoft.EntityFrameworkCore;
using TripWise.Application.Common.Paging;
using TripWise.Application.Common.Persistence;
using TripWise.Application.Common.Results;
using TripWise.Application.Features.Buses;
using TripWise.Domain.Companies;
using TripWise.Domain.Trips;

namespace TripWise.Application.Features.Trips;

/// <summary>
/// Trip search. The number of queries is independent of the number of results; a search runs at most four SQL commands:
/// (1) the total count, (2) the trips on the page, (3) the free seat counts of those trips (a single GROUP BY),
/// (4) the amenities of those trips' buses. There is no separate query per trip (N+1);
/// <c>TripSearchQueryCountTests</c> proves this by counting commands.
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

        // The requested day (and the time window, if any) is converted to a UTC range, then intersected with the sales window.
        var (from, to) = query.TimeWindow is { } window ? window.RangeUtc(date) : Common.Time.TurkeyTime.DayRangeUtc(date);
        from = from > salesFrom ? from : salesFrom;
        to = to < salesTo ? to : salesTo;

        if (from >= to)
        {
            // A past day or one beyond the 30-day horizon: an empty result without going to the database at all.
            return Empty(query);
        }

        var origin = query.Origin.Trim();
        var destination = query.Destination.Trim();

        // The city comparison is done with the collation of the Stations.City column (Latin1_General_100_CI_AI):
        // "izmir", "IZMIR" and "İzmir" are equal. That is why functions such as ToLower/Replace, which make the index
        // unusable, are not written.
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

        // Command 1: the total count.
        var totalCount = await trips.CountAsync(cancellationToken);

        if (totalCount == 0)
        {
            return Empty(query);
        }

        // Command 2: only the requested page (OFFSET/FETCH in the database). Id is the second sort key so that the order
        // of trips departing at the same time stays the same on every call.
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
    /// Adds the seat counts and the amenities to the trips on the page: two commands however many trips there are.
    /// </summary>
    private async Task<List<TripSummaryDto>> ToSummariesAsync(List<TripRow> rows, DateTime utcNow, CancellationToken cancellationToken)
    {
        var tripIds = rows.Select(r => r.Id).ToList();
        var busIds = rows.Select(r => r.BusId).Distinct().ToList();

        // Command 3: the free seat counts of ALL trips on the page in a single query. First a projection to the three needed
        // columns (JOIN to Seat), then grouping by TripId; Count(condition) becomes COUNT(CASE WHEN ... END) in SQL.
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

        // Command 4: the amenities of the buses on the page (many-to-many). Had it been JOINed to the main query, every trip
        // row would be multiplied by the number of amenities; a separate, small query is cheaper.
        var amenities = await db.Buses
            .AsNoTracking()
            .Where(b => busIds.Contains(b.Id))
            .SelectMany(b => b.Amenities, (b, a) => new { BusId = b.Id, a.Code, a.Name })
            .ToListAsync(cancellationToken);

        // ToLookup: a key → values dictionary; returns an empty sequence for a missing key (no null check needed).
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

    /// <summary>A flat row fetched in a single SQL query: trip + company + two stations + bus columns.</summary>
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
        // A projection instead of loading entities with Include: EF builds the needed JOINs itself and selects only these
        // columns (no SELECT *, no change tracking and no unused columns).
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
