using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using TripWise.Application.Common.Paging;
using TripWise.Application.Common.Persistence;
using TripWise.Application.Common.Results;
using TripWise.Application.Common.Security;
using TripWise.Application.Features.Companies;
using TripWise.Domain.Companies;

namespace TripWise.Application.Features.Buses;

internal sealed class BusService(IApplicationDbContext db, ICurrentUser currentUser) : IBusService
{
    // Bus has no Company navigation; the company name is read with a subquery inside the same SQL statement
    // (it is not a separate command).
    private Expression<Func<Bus, BusRow>> RowProjection => b => new BusRow(
        b.Id,
        b.CompanyId,
        db.Companies.Where(c => c.Id == b.CompanyId).Select(c => c.Name).First(),
        b.PlateNumber,
        b.Model,
        b.Layout,
        b.SeatCount,
        b.IsActive,
        b.RowVersion);

    public async Task<Result<PagedResult<BusDto>>> ListAsync(BusListQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var scope = currentUser.ResolveCompanyFilter(query.CompanyId);

        if (scope.IsFailure)
        {
            return scope.Error;
        }

        var buses = db.Buses.AsNoTracking();

        if (scope.Value is { } companyId)
        {
            buses = buses.Where(b => b.CompanyId == companyId);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var search = query.Search.Trim();
            buses = buses.Where(b => b.PlateNumber.Contains(search) || b.Model.Contains(search));
        }

        var totalCount = await buses.CountAsync(cancellationToken);
        var rows = await buses
            .OrderBy(b => b.PlateNumber)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .Select(RowProjection)
            .ToListAsync(cancellationToken);

        return new PagedResult<BusDto>(await WithAmenitiesAsync(rows, cancellationToken), query.Page, query.PageSize, totalCount);
    }

    public async Task<Result<BusDto>> GetByIdAsync(Guid id, CancellationToken cancellationToken)
    {
        var row = await db.Buses
            .AsNoTracking()
            .Where(b => b.Id == id)
            .Select(RowProjection)
            .FirstOrDefaultAsync(cancellationToken);

        if (row is null)
        {
            return BusErrors.NotFound(id);
        }

        if (currentUser.EnsureCanManageCompany(row.CompanyId) is { IsFailure: true } forbidden)
        {
            return forbidden.Error;
        }

        return (await WithAmenitiesAsync([row], cancellationToken))[0];
    }

    public async Task<Result<BusDto>> CreateAsync(CreateBusRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (currentUser.EnsureCanManageCompany(request.CompanyId) is { IsFailure: true } forbidden)
        {
            return forbidden.Error;
        }

        if (!await db.Companies.AnyAsync(c => c.Id == request.CompanyId, cancellationToken))
        {
            return BusErrors.CompanyNotFound(request.CompanyId);
        }

        var plate = NormalizePlate(request.PlateNumber!);

        if (await db.Buses.AnyAsync(b => b.PlateNumber == plate, cancellationToken))
        {
            return BusErrors.PlateTaken(plate);
        }

        var amenities = await ResolveAmenitiesAsync(request.AmenityCodes, cancellationToken);

        if (amenities.IsFailure)
        {
            return amenities.Error;
        }

        if (!BusLayoutCodes.TryParse(request.Layout, out var layout))
        {
            return BusErrors.InvalidLayout();
        }

        // Domain rule: Bus.Create generates the seats according to the layout (2+1 → 3 per row, 2+2 → 4).
        // The bus and its seats are written in one SaveChanges, in one transaction.
        var bus = Bus.Create(request.CompanyId, plate, request.Model!, layout, request.Rows);

        foreach (var amenity in amenities.Value)
        {
            bus.AddAmenity(amenity);
        }

        db.Buses.Add(bus);
        await db.SaveChangesAsync(cancellationToken);

        return await GetByIdAsync(bus.Id, cancellationToken);
    }

    public async Task<Result<BusDto>> UpdateAsync(Guid id, UpdateBusRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        // Include is appropriate here: we are going to CHANGE the amenity list, so the real collection tracked
        // by EF is needed. (Read queries use a projection instead of Include.)
        var bus = await db.Buses.Include(b => b.Amenities).FirstOrDefaultAsync(b => b.Id == id, cancellationToken);

        if (bus is null)
        {
            return BusErrors.NotFound(id);
        }

        if (currentUser.EnsureCanManageCompany(bus.CompanyId) is { IsFailure: true } forbidden)
        {
            return forbidden.Error;
        }

        if (RowVersionGuard.Expect(db, bus, b => b.RowVersion, request.RowVersion!) is { } conflict)
        {
            return conflict;
        }

        var plate = NormalizePlate(request.PlateNumber!);

        if (plate != bus.PlateNumber && await db.Buses.AnyAsync(b => b.PlateNumber == plate && b.Id != id, cancellationToken))
        {
            return BusErrors.PlateTaken(plate);
        }

        var amenities = await ResolveAmenitiesAsync(request.AmenityCodes, cancellationToken);

        if (amenities.IsFailure)
        {
            return amenities.Error;
        }

        bus.UpdateDetails(plate, request.Model!);

        var wanted = amenities.Value.Select(a => a.Id).ToHashSet();

        foreach (var existing in bus.Amenities.Where(a => !wanted.Contains(a.Id)).ToList())
        {
            bus.RemoveAmenity(existing.Id);
        }

        foreach (var amenity in amenities.Value)
        {
            bus.AddAmenity(amenity);
        }

        if (request.IsActive)
        {
            bus.Activate();
        }
        else
        {
            bus.Deactivate();
        }

        // If only the amenities changed, the Buses row would not change and the version would not advance (amenities
        // are in a join table). Marking a column as "modified" forces the UPDATE: every successful update yields a new version.
        db.Entry(bus).Property(b => b.Model).IsModified = true;

        await db.SaveChangesAsync(cancellationToken);
        return await GetByIdAsync(id, cancellationToken);
    }

    public async Task<Result> DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        var companyId = await db.Buses.Where(b => b.Id == id).Select(b => (Guid?)b.CompanyId).FirstOrDefaultAsync(cancellationToken);

        if (companyId is null)
        {
            return BusErrors.NotFound(id);
        }

        if (currentUser.EnsureCanManageCompany(companyId.Value) is { IsFailure: true } forbidden)
        {
            return forbidden.Error;
        }

        // A single conditional DELETE: a bus that has trips is not deleted. The seats (Seats) and amenity links go
        // with it through ON DELETE CASCADE in the database; they are not loaded into memory.
        var deleted = await db.Buses
            .Where(b => b.Id == id && !db.Trips.Any(t => t.BusId == id))
            .ExecuteDeleteAsync(cancellationToken);

        return deleted == 1 ? Result.Success() : BusErrors.InUse();
    }

    private static string NormalizePlate(string plate) => plate.Trim().ToUpperInvariant();

    /// <summary>Converts the codes to Amenity entities (tracked objects; needed to add the relationship rows).</summary>
    private async Task<Result<List<Amenity>>> ResolveAmenitiesAsync(IReadOnlyList<string>? codes, CancellationToken cancellationToken)
    {
        var wanted = (codes ?? []).Select(code => code.Trim().ToLowerInvariant()).Distinct().ToList();

        if (wanted.Count == 0)
        {
            return Result.Success(new List<Amenity>());
        }

        var found = await db.Amenities.Where(a => wanted.Contains(a.Code)).ToListAsync(cancellationToken);
        var unknown = wanted.Except(found.Select(a => a.Code)).ToList();

        return unknown.Count > 0 ? BusErrors.UnknownAmenities(unknown) : found;
    }

    /// <summary>Attaches the amenities of all buses on the page in a single query (no query per bus).</summary>
    private async Task<List<BusDto>> WithAmenitiesAsync(List<BusRow> rows, CancellationToken cancellationToken)
    {
        var ids = rows.Select(r => r.Id).ToList();

        var amenities = await db.Buses
            .AsNoTracking()
            .Where(b => ids.Contains(b.Id))
            .SelectMany(b => b.Amenities, (b, a) => new { BusId = b.Id, a.Code })
            .ToListAsync(cancellationToken);

        var byBus = amenities.OrderBy(a => a.Code, StringComparer.Ordinal).ToLookup(a => a.BusId, a => a.Code);

        return [.. rows.Select(r => new BusDto(
            r.Id,
            r.CompanyId,
            r.CompanyName,
            r.PlateNumber,
            r.Model,
            BusLayoutCodes.ToCode(r.Layout),
            r.SeatCount,
            r.IsActive,
            [.. byBus[r.Id]],
            r.RowVersion))];
    }

    private sealed record BusRow(Guid Id, Guid CompanyId, string CompanyName, string PlateNumber, string Model, BusLayout Layout, int SeatCount, bool IsActive, byte[] RowVersion);
}
