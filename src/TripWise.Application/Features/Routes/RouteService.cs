using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using TripWise.Application.Common.Paging;
using TripWise.Application.Common.Persistence;
using TripWise.Application.Common.Results;
using TripWise.Application.Common.Security;
using TripWise.Application.Features.Companies;
using TripWise.Domain.Routes;

namespace TripWise.Application.Features.Routes;

internal sealed class RouteService(IApplicationDbContext db, ICurrentUser currentUser) : IRouteService
{
    // Route has no Company navigation; the company name is read with a subquery in the same SQL statement.
    private Expression<Func<Route, RouteDto>> ToDto => r => new RouteDto(
        r.Id,
        r.CompanyId,
        db.Companies.Where(c => c.Id == r.CompanyId).Select(c => c.Name).First(),
        r.Code,
        r.Name,
        r.OriginStation!.City,
        r.DestinationStation!.City,
        r.DistanceKm,
        r.DurationMinutes,
        r.IsActive,
        r.RowVersion);

    public async Task<Result<PagedResult<RouteDto>>> ListAsync(RouteListQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var scope = currentUser.ResolveCompanyFilter(query.CompanyId);

        if (scope.IsFailure)
        {
            return scope.Error;
        }

        var routes = db.Routes.AsNoTracking();

        if (scope.Value is { } companyId)
        {
            routes = routes.Where(r => r.CompanyId == companyId);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var search = query.Search.Trim();
            routes = routes.Where(r => r.Code.Contains(search) || r.Name.Contains(search));
        }

        return await routes
            .OrderBy(r => r.Code)
            .ThenBy(r => r.Id)
            .Select(ToDto)
            .ToPagedResultAsync(query, cancellationToken);
    }

    public async Task<Result<RouteDetailDto>> GetByIdAsync(Guid id, CancellationToken cancellationToken)
    {
        var route = await db.Routes.AsNoTracking().Where(r => r.Id == id).Select(ToDto).FirstOrDefaultAsync(cancellationToken);

        if (route is null)
        {
            return RouteErrors.NotFound(id);
        }

        if (currentUser.EnsureCanManageCompany(route.CompanyId) is { IsFailure: true } forbidden)
        {
            return forbidden.Error;
        }

        var stops = await db.RouteStops
            .AsNoTracking()
            .Where(s => s.RouteId == id)
            .OrderBy(s => s.Sequence)
            .Select(s => new RouteStopDto(s.Sequence, s.StationId, s.Station!.City, s.Station.Name, s.MinutesFromStart))
            .ToListAsync(cancellationToken);

        return new RouteDetailDto(route, stops);
    }

    public async Task<Result<RouteDetailDto>> CreateAsync(CreateRouteRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (currentUser.EnsureCanManageCompany(request.CompanyId) is { IsFailure: true } forbidden)
        {
            return forbidden.Error;
        }

        if (!await db.Companies.AnyAsync(c => c.Id == request.CompanyId, cancellationToken))
        {
            return RouteErrors.CompanyNotFound(request.CompanyId);
        }

        var code = request.Code!.Trim().ToUpperInvariant();

        if (await db.Routes.AnyAsync(r => r.CompanyId == request.CompanyId && r.Code == code, cancellationToken))
        {
            return RouteErrors.CodeTaken(code);
        }

        // The cities of all stops in a single query (no query per stop).
        var stops = request.Stops!;
        var stationIds = stops.Select(s => s.StationId).ToList();
        var cities = await db.Stations
            .AsNoTracking()
            .Where(s => stationIds.Contains(s.Id) && s.IsActive)
            .ToDictionaryAsync(s => s.Id, s => s.City, cancellationToken);

        var unknown = stationIds.Where(id => !cities.ContainsKey(id)).ToList();

        if (unknown.Count > 0)
        {
            return RouteErrors.UnknownStations(unknown);
        }

        var name = string.IsNullOrWhiteSpace(request.Name)
            ? $"{cities[stationIds[0]]} - {cities[stationIds[^1]]}"
            : request.Name.Trim();

        // Route.Create applies the domain rules (at least two stops, increasing minutes...) and produces the RouteStops.
        var route = Route.Create(request.CompanyId, code, name, request.DistanceKm, [.. stops.Select(s => (s.StationId, s.MinutesFromStart))]);

        db.Routes.Add(route);
        await db.SaveChangesAsync(cancellationToken);

        return await GetByIdAsync(route.Id, cancellationToken);
    }

    public async Task<Result<RouteDetailDto>> UpdateAsync(Guid id, UpdateRouteRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var route = await db.Routes.FirstOrDefaultAsync(r => r.Id == id, cancellationToken);

        if (route is null)
        {
            return RouteErrors.NotFound(id);
        }

        if (currentUser.EnsureCanManageCompany(route.CompanyId) is { IsFailure: true } forbidden)
        {
            return forbidden.Error;
        }

        if (RowVersionGuard.Expect(db, route, r => r.RowVersion, request.RowVersion!) is { } conflict)
        {
            return conflict;
        }

        route.UpdateDetails(request.Name!, request.DistanceKm);

        if (request.IsActive)
        {
            route.Activate();
        }
        else
        {
            route.Deactivate();
        }

        await db.SaveChangesAsync(cancellationToken);
        return await GetByIdAsync(id, cancellationToken);
    }

    public async Task<Result> DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        var companyId = await db.Routes.Where(r => r.Id == id).Select(r => (Guid?)r.CompanyId).FirstOrDefaultAsync(cancellationToken);

        if (companyId is null)
        {
            return RouteErrors.NotFound(id);
        }

        if (currentUser.EnsureCanManageCompany(companyId.Value) is { IsFailure: true } forbidden)
        {
            return forbidden.Error;
        }

        // A single conditional DELETE; the stops (RouteStops) are deleted along with it via ON DELETE CASCADE.
        var deleted = await db.Routes
            .Where(r => r.Id == id && !db.Trips.Any(t => t.RouteId == id))
            .ExecuteDeleteAsync(cancellationToken);

        return deleted == 1 ? Result.Success() : RouteErrors.InUse();
    }
}
