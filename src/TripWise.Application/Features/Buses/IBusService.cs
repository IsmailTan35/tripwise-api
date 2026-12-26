using TripWise.Application.Common.Paging;
using TripWise.Application.Common.Results;

namespace TripWise.Application.Features.Buses;

/// <summary>Otobüs yönetimi. Admin tüm firmaların, CompanyAdmin yalnızca kendi firmasının otobüslerini yönetir.</summary>
public interface IBusService
{
    Task<Result<PagedResult<BusDto>>> ListAsync(BusListQuery query, CancellationToken cancellationToken);

    Task<Result<BusDto>> GetByIdAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Otobüsü ekler; koltukları düzenine göre üretir.</summary>
    Task<Result<BusDto>> CreateAsync(CreateBusRequest request, CancellationToken cancellationToken);

    Task<Result<BusDto>> UpdateAsync(Guid id, UpdateBusRequest request, CancellationToken cancellationToken);

    /// <summary>Seferi olmayan otobüsü koltuklarıyla siler; seferi varsa 409.</summary>
    Task<Result> DeleteAsync(Guid id, CancellationToken cancellationToken);
}
