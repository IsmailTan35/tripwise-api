using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using TripWise.Application.Common.Paging;
using TripWise.Application.Common.Persistence;
using TripWise.Application.Common.Results;
using TripWise.Application.Common.Security;
using TripWise.Application.Common.Time;
using TripWise.Application.Features.Companies;
using TripWise.Domain.Trips;

namespace TripWise.Application.Features.Trips;

internal sealed class AdminTripService(
    IApplicationDbContext db,
    ICurrentUser currentUser,
    IBusScheduleLock scheduleLock,
    TimeProvider timeProvider) : IAdminTripService
{
    // The seat counts are correlated subqueries: part of the SAME SQL command as the main SELECT,
    // not a separate command per trip. The list is returned with two commands regardless of page size (count + page).
    private static readonly Expression<Func<Trip, AdminTripDto>> ToDto = t => new AdminTripDto(
        t.Id,
        t.CompanyId,
        t.Company!.Name,
        t.RouteId,
        t.Route!.Code,
        t.Route.Name,
        t.BusId,
        t.Bus!.PlateNumber,
        t.DepartureAt,
        t.ArrivalAt,
        t.BasePrice,
        t.Status,
        t.Bus.SeatCount,
        t.Seats.Count(s => s.Status == TripSeatStatus.Sold),
        t.Seats.Count(s => s.Status == TripSeatStatus.Held),
        t.RowVersion);

    public async Task<Result<PagedResult<AdminTripDto>>> ListAsync(AdminTripListQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var scope = currentUser.ResolveCompanyFilter(query.CompanyId);

        if (scope.IsFailure)
        {
            return scope.Error;
        }

        var trips = db.Trips.AsNoTracking();

        if (scope.Value is { } companyId)
        {
            trips = trips.Where(t => t.CompanyId == companyId);
        }

        if (query.RouteId is { } routeId)
        {
            trips = trips.Where(t => t.RouteId == routeId);
        }

        if (query.BusId is { } busId)
        {
            trips = trips.Where(t => t.BusId == busId);
        }

        if (query.From is { } from)
        {
            var fromUtc = TurkeyTime.DayRangeUtc(from).Start;
            trips = trips.Where(t => t.DepartureAt >= fromUtc);
        }

        if (query.To is { } to)
        {
            var toUtc = TurkeyTime.DayRangeUtc(to).End;
            trips = trips.Where(t => t.DepartureAt < toUtc);
        }

        if (query.Status is { } status)
        {
            trips = trips.Where(t => t.Status == status);
        }

        return await trips
            .OrderBy(t => t.DepartureAt)
            .ThenBy(t => t.Id)
            .Select(ToDto)
            .ToPagedResultAsync(query, cancellationToken);
    }

    public async Task<Result<AdminTripDto>> GetByIdAsync(Guid id, CancellationToken cancellationToken)
    {
        var trip = await db.Trips.AsNoTracking().Where(t => t.Id == id).Select(ToDto).FirstOrDefaultAsync(cancellationToken);

        if (trip is null)
        {
            return TripErrors.NotFound(id);
        }

        return currentUser.EnsureCanManageCompany(trip.CompanyId) is { IsFailure: true } denied ? denied.Error : trip;
    }

    public async Task<Result<AdminTripDto>> CreateAsync(CreateTripRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var route = await db.Routes.FirstOrDefaultAsync(r => r.Id == request.RouteId, cancellationToken);

        if (route is null)
        {
            return TripErrors.RouteNotFound(request.RouteId);
        }

        if (currentUser.EnsureCanManageCompany(route.CompanyId) is { IsFailure: true } forbidden)
        {
            return forbidden.Error;
        }

        // The bus is loaded with its seats: Trip.Schedule will produce a TripSeat for every seat.
        var bus = await db.Buses.Include(b => b.Seats).FirstOrDefaultAsync(b => b.Id == request.BusId, cancellationToken);

        if (bus is null)
        {
            return TripErrors.BusNotFound(request.BusId);
        }

        if (currentUser.EnsureCanManageCompany(bus.CompanyId) is { IsFailure: true } forbiddenBus)
        {
            return forbiddenBus.Error;
        }

        if (!route.IsActive || !bus.IsActive)
        {
            return TripErrors.InactiveRouteOrBus();
        }

        var departureAt = request.DepartureAt.ToUniversalTime();
        var arrivalAt = departureAt.AddMinutes(route.DurationMinutes);

        if (departureAt <= timeProvider.GetUtcNow().UtcDateTime)
        {
            return TripErrors.DepartureInPast();
        }

        // The domain rules run here (same company, positive price...); on a violation DomainException → 422.
        var trip = Trip.Schedule(route, bus, departureAt, arrivalAt, request.BasePrice, request.SingleSeatSurcharge);

        // "await using": the transaction is closed when the block ends; if Commit was not called it is rolled back.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await scheduleLock.AcquireAsync(bus.Id, cancellationToken);

        if (await FindOverlapAsync(bus.Id, departureAt, arrivalAt, exceptTripId: null, cancellationToken) is { } overlap)
        {
            return TripErrors.BusOverlap(overlap);
        }

        // The trip + all TripSeat rows in a single SaveChanges: EF sends the INSERTs as a batch;
        // 48 separate round trips are not made for 48 seats.
        db.Trips.Add(trip);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return await GetByIdAsync(trip.Id, cancellationToken);
    }

    public async Task<Result<AdminTripDto>> UpdateAsync(Guid id, UpdateTripRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var header = await db.Trips
            .AsNoTracking()
            .Where(t => t.Id == id)
            .Select(t => new { t.CompanyId, t.BusId, t.Status, t.Route!.DurationMinutes })
            .FirstOrDefaultAsync(cancellationToken);

        if (header is null)
        {
            return TripErrors.NotFound(id);
        }

        if (currentUser.EnsureCanManageCompany(header.CompanyId) is { IsFailure: true } forbidden)
        {
            return forbidden.Error;
        }

        if (header.Status != TripStatus.Scheduled)
        {
            return TripErrors.NotEditable();
        }

        var departureAt = request.DepartureAt.ToUniversalTime();
        var arrivalAt = departureAt.AddMinutes(header.DurationMinutes);

        if (departureAt <= timeProvider.GetUtcNow().UtcDateTime)
        {
            return TripErrors.DepartureInPast();
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await scheduleLock.AcquireAsync(header.BusId, cancellationToken);

        if (await FindOverlapAsync(header.BusId, departureAt, arrivalAt, exceptTripId: id, cancellationToken) is { } overlap)
        {
            return TripErrors.BusOverlap(overlap);
        }

        // The seats are loaded with tracking: the price difference will be applied to unsold seats. Every TripSeat row
        // has a RowVersion; if a passenger holds or buys a seat after we read it, the UPDATE affects 0 rows,
        // EF throws DbUpdateConcurrencyException and the API returns 409 (the admin retries).
        var trip = await db.Trips.Include(t => t.Seats).FirstAsync(t => t.Id == id, cancellationToken);

        // The trip's own version: if two admins edit the same trip at the same time, the second one gets 409.
        if (RowVersionGuard.Expect(db, trip, t => t.RowVersion, request.RowVersion!) is { } conflict)
        {
            return conflict;
        }

        trip.Reschedule(departureAt, arrivalAt);
        trip.ChangeBasePrice(request.BasePrice);

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return await GetByIdAsync(id, cancellationToken);
    }

    public async Task<Result<AdminTripDto>> CancelAsync(Guid id, CancellationToken cancellationToken)
    {
        var trip = await db.Trips.FirstOrDefaultAsync(t => t.Id == id, cancellationToken);

        if (trip is null)
        {
            return TripErrors.NotFound(id);
        }

        if (currentUser.EnsureCanManageCompany(trip.CompanyId) is { IsFailure: true } forbidden)
        {
            return forbidden.Error;
        }

        // A departed trip cannot be cancelled: Trip.Cancel throws DomainException → 422.
        trip.Cancel();
        await db.SaveChangesAsync(cancellationToken);

        return await GetByIdAsync(id, cancellationToken);
    }

    public async Task<Result> DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        var companyId = await db.Trips.Where(t => t.Id == id).Select(t => (Guid?)t.CompanyId).FirstOrDefaultAsync(cancellationToken);

        if (companyId is null)
        {
            return TripErrors.NotFound(id);
        }

        if (currentUser.EnsureCanManageCompany(companyId.Value) is { IsFailure: true } forbidden)
        {
            return forbidden.Error;
        }

        // The condition and the delete in a single SQL statement (DELETE ... WHERE NOT EXISTS ...): no sale can slip in
        // between the check and the delete. A trip with no sold/held seat and no reservation at all is deleted; the TripSeat
        // rows go along with it via ON DELETE CASCADE.
        var deleted = await db.Trips
            .Where(t => t.Id == id
                && !t.Seats.Any(s => s.Status != TripSeatStatus.Available)
                && !db.Reservations.Any(r => r.TripId == id))
            .ExecuteDeleteAsync(cancellationToken);

        return deleted == 1 ? Result.Success() : TripErrors.HasSoldSeats();
    }

    /// <summary>
    /// Returns the departure of a (non-cancelled) trip of the bus that overlaps the given interval, if any. Two intervals
    /// overlap if one starts before the other ends: <c>existing.Departure &lt; new.Arrival AND existing.Arrival &gt; new.Departure</c>.
    /// </summary>
    private async Task<DateTime?> FindOverlapAsync(Guid busId, DateTime departureAt, DateTime arrivalAt, Guid? exceptTripId, CancellationToken cancellationToken)
    {
        return await db.Trips
            .AsNoTracking()
            .Where(t => t.BusId == busId && t.Id != exceptTripId)
            .Where(t =>
                (t.Status != TripStatus.Cancelled && t.DepartureAt < arrivalAt && t.ArrivalAt > departureAt)

                // The unique index (BusId, DepartureAt) also counts a cancelled trip; the same departure instant is a conflict in every case.
                || t.DepartureAt == departureAt)
            .OrderBy(t => t.DepartureAt)
            .Select(t => (DateTime?)t.DepartureAt)
            .FirstOrDefaultAsync(cancellationToken);
    }
}
