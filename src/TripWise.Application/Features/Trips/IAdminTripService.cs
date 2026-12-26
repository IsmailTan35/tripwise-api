using TripWise.Application.Common.Paging;
using TripWise.Application.Common.Results;

namespace TripWise.Application.Features.Trips;

/// <summary>Sefer yönetimi. Admin tüm firmaların, CompanyAdmin yalnızca kendi firmasının seferlerini yönetir.</summary>
public interface IAdminTripService
{
    Task<Result<PagedResult<AdminTripDto>>> ListAsync(AdminTripListQuery query, CancellationToken cancellationToken);

    Task<Result<AdminTripDto>> GetByIdAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// Seferi planlar ve otobüsün her koltuğu için bir TripSeat satırı üretir. Aynı otobüs çakışan saatlerde
    /// iki sefere atanamaz (409).
    /// </summary>
    Task<Result<AdminTripDto>> CreateAsync(CreateTripRequest request, CancellationToken cancellationToken);

    /// <summary>Kalkış zamanını ve taban fiyatı günceller.</summary>
    Task<Result<AdminTripDto>> UpdateAsync(Guid id, UpdateTripRequest request, CancellationToken cancellationToken);

    /// <summary>Seferi iptal eder (durum Cancelled olur; satır ve koltuk kayıtları kalır).</summary>
    Task<Result<AdminTripDto>> CancelAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Hiç satışı, tutulan koltuğu ve rezervasyonu olmayan seferi siler; aksi hâlde 409 (iptal edilmelidir).</summary>
    Task<Result> DeleteAsync(Guid id, CancellationToken cancellationToken);
}
