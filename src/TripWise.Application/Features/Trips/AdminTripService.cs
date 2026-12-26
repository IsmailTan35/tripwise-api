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
    // Koltuk sayıları ilişkili alt sorgulardır (correlated subquery): ana SELECT ile AYNI SQL komutunun parçası,
    // sefer başına ayrı bir komut değil. Liste, sayfa boyutundan bağımsız iki komutla döner (sayı + sayfa).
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

        // Otobüs koltuklarıyla yüklenir: Trip.Schedule her koltuk için bir TripSeat üretecek.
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

        // Alan kuralları burada çalışır (aynı firma, pozitif fiyat...); ihlalde DomainException → 422.
        var trip = Trip.Schedule(route, bus, departureAt, arrivalAt, request.BasePrice, request.SingleSeatSurcharge);

        // "await using": blok bitince transaction kapatılır; Commit çağrılmadıysa geri alınır (rollback).
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await scheduleLock.AcquireAsync(bus.Id, cancellationToken);

        if (await FindOverlapAsync(bus.Id, departureAt, arrivalAt, exceptTripId: null, cancellationToken) is { } overlap)
        {
            return TripErrors.BusOverlap(overlap);
        }

        // Sefer + tüm TripSeat satırları tek SaveChanges'te: EF, INSERT'leri toplu (batch) gönderir;
        // 48 koltuk için 48 ayrı gidiş-dönüş yapılmaz.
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

        // Koltuklar izlenerek yüklenir: fiyat farkı satılmamış koltuklara yansıyacak. Her TripSeat satırında
        // RowVersion vardır; biz okuduktan sonra bir yolcu koltuğu tutar ya da satın alırsa UPDATE 0 satır etkiler,
        // EF DbUpdateConcurrencyException fırlatır ve API 409 döner (yönetici yeniden dener).
        var trip = await db.Trips.Include(t => t.Seats).FirstAsync(t => t.Id == id, cancellationToken);

        // Seferin kendi sürümü: iki yönetici aynı seferi aynı anda düzenlerse ikincisi 409 alır.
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

        // Kalkmış sefer iptal edilemez: Trip.Cancel DomainException fırlatır → 422.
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

        // Koşul ve silme tek SQL ifadesinde (DELETE ... WHERE NOT EXISTS ...): denetim ile silme arasına bir satış
        // giremez. Hiçbir koltuğu satılmamış/tutulmamış ve hiç rezervasyonu olmayan sefer silinir; TripSeat
        // satırları ON DELETE CASCADE ile birlikte gider.
        var deleted = await db.Trips
            .Where(t => t.Id == id
                && !t.Seats.Any(s => s.Status != TripSeatStatus.Available)
                && !db.Reservations.Any(r => r.TripId == id))
            .ExecuteDeleteAsync(cancellationToken);

        return deleted == 1 ? Result.Success() : TripErrors.HasSoldSeats();
    }

    /// <summary>
    /// Otobüsün verilen aralıkla kesişen (iptal edilmemiş) bir seferi varsa onun kalkışını döner. İki aralık,
    /// biri diğeri bitmeden başlıyorsa kesişir: <c>mevcut.Kalkış &lt; yeni.Varış AND mevcut.Varış &gt; yeni.Kalkış</c>.
    /// </summary>
    private async Task<DateTime?> FindOverlapAsync(Guid busId, DateTime departureAt, DateTime arrivalAt, Guid? exceptTripId, CancellationToken cancellationToken)
    {
        return await db.Trips
            .AsNoTracking()
            .Where(t => t.BusId == busId && t.Id != exceptTripId)
            .Where(t =>
                (t.Status != TripStatus.Cancelled && t.DepartureAt < arrivalAt && t.ArrivalAt > departureAt)

                // (BusId, DepartureAt) benzersiz indeksi iptal edilmiş seferi de sayar; aynı kalkış anı her durumda çakışmadır.
                || t.DepartureAt == departureAt)
            .OrderBy(t => t.DepartureAt)
            .Select(t => (DateTime?)t.DepartureAt)
            .FirstOrDefaultAsync(cancellationToken);
    }
}
