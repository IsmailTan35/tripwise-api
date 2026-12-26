using TripWise.Application.Common.Paging;
using TripWise.Application.Common.Results;

namespace TripWise.Application.Features.Trips;

/// <summary>
/// Sefer arama ve sefer ayrıntısı. HTTP'den bağımsızdır: <c>TripsController</c> ve asistanın
/// <c>search_trips</c> aracı aynı servisi çağırır.
/// </summary>
public interface ITripSearchService
{
    /// <summary>
    /// Satışa açık (planlı, kalkmamış, 30 günlük ufuk içindeki) seferleri kalkışa göre sıralı döner.
    /// Geçmiş ya da ufuk dışı bir tarih hata değildir; boş sayfa döner.
    /// </summary>
    Task<PagedResult<TripSummaryDto>> SearchAsync(TripSearchQuery query, CancellationToken cancellationToken);

    /// <summary>Tek sefer; geçmiş ve iptal edilmiş seferler de döner (bilet ekranı için), durum alanıyla.</summary>
    Task<Result<TripDetailDto>> GetByIdAsync(Guid id, CancellationToken cancellationToken);
}
