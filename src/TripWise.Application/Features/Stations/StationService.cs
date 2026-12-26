using Microsoft.EntityFrameworkCore;
using TripWise.Application.Common.Paging;
using TripWise.Application.Common.Persistence;
using TripWise.Application.Common.Results;

namespace TripWise.Application.Features.Stations;

// "Primary constructor": sınıf adının yanındaki parametreler kurucu parametreleridir ve sınıfın her yerinde
// kullanılabilir. Bağımlılıklar (burada db) DI kabı tarafından verilir.
internal sealed class StationService(IApplicationDbContext db) : IStationService
{
    public Task<PagedResult<StationDto>> ListAsync(StationListQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        // AsNoTracking: yalnızca okuyoruz; EF'in değişiklik izleme maliyetini ödemeyiz.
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

        // Select ile yalnızca gereken sütunlar çekilir (SELECT Id, City, Name); varlığın tamamı yüklenmez.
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

        // Örtük dönüşümler sayesinde hem DTO hem AppError doğrudan Result<StationDto> olarak dönebilir.
        return station is null ? StationErrors.NotFound(id) : station;
    }
}
