using Microsoft.EntityFrameworkCore;
using TripWise.Application.Common.Paging;
using TripWise.Application.Common.Persistence;
using TripWise.Application.Common.Results;

namespace TripWise.Application.Features.Stations;

// "Primary constructor": the parameters next to the class name are constructor parameters and can be used
// anywhere in the class. The dependencies (db here) are supplied by the DI container.
internal sealed class StationService(IApplicationDbContext db) : IStationService
{
    public Task<PagedResult<StationDto>> ListAsync(StationListQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        // AsNoTracking: we only read; we do not pay the cost of EF's change tracking.
        var stations = db.Stations.AsNoTracking().Where(s => s.IsActive);

        if (!string.IsNullOrWhiteSpace(query.City))
        {
            var city = query.City.Trim();
            stations = stations.Where(s => s.City == city);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var search = query.Search.Trim();
            stations = stations.Where(s => s.City.Contains(search) || s.Name.Contains(search));
        }

        // With Select only the needed columns are fetched (SELECT Id, City, Name); the whole entity is not loaded.
        return stations
            .OrderBy(s => s.City)
            .ThenBy(s => s.Name)
            .Select(s => new StationDto(s.Id, s.City, s.Name))
            .ToPagedResultAsync(query, cancellationToken);
    }

    public async Task<Result<StationDto>> GetByIdAsync(Guid id, CancellationToken cancellationToken)
    {
        var station = await db.Stations
            .AsNoTracking()
            .Where(s => s.Id == id && s.IsActive)
            .Select(s => new StationDto(s.Id, s.City, s.Name))
            .FirstOrDefaultAsync(cancellationToken);

        // Thanks to implicit conversions, both the DTO and an AppError can be returned directly as Result<StationDto>.
        return station is null ? StationErrors.NotFound(id) : station;
    }
}
