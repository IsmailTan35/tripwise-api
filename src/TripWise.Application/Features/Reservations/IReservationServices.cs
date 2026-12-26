using TripWise.Application.Common.Paging;
using TripWise.Application.Common.Results;

namespace TripWise.Application.Features.Reservations;

/// <summary>
/// Taslak rezervasyon oluşturur ve koltukları tutar. HTTP'ye bağlı değildir (<c>ICurrentUser</c> okumaz): kullanıcı
/// ve kaynak komutla gelir. Asistanın <c>create_reservation_draft</c> aracı bu servisi doğrudan çağırır.
/// </summary>
public interface IReservationDraftService
{
    /// <summary>
    /// Hatalar: <c>validation.failed</c> (400), <c>trip.not_found</c> (404), <c>reservation.too_many_seats</c>,
    /// <c>reservation.trip_not_on_sale</c>, <c>reservation.seat_not_found</c> (422),
    /// <c>reservation.seats_unavailable</c>, <c>reservation.seats_busy</c> (409).
    /// </summary>
    Task<Result<ReservationDto>> CreateDraftAsync(CreateReservationDraftCommand command, CancellationToken cancellationToken);
}

/// <summary>Oturum sahibinin kendi rezervasyonu üzerindeki işlemler (<c>ICurrentUser</c> ile).</summary>
public interface IReservationService
{
    /// <summary>Taslağa yolcuları yazar ve ödeme bekleyen duruma geçirir. Tutma süresi uzamaz.</summary>
    Task<Result<ReservationDto>> ConfirmAsync(Guid reservationId, ConfirmReservationRequest request, CancellationToken cancellationToken);

    /// <summary>İptal eder; kesinleşmiş rezervasyonda firmanın kuralına göre iade yapar.</summary>
    Task<Result<ReservationCancellationDto>> CancelAsync(Guid reservationId, CancelReservationRequest? request, CancellationToken cancellationToken);

    /// <summary>Kesinleşmiş rezervasyon şimdi iptal edilirse ne kadar iade edileceğini hesaplar; hiçbir şeyi değiştirmez.</summary>
    Task<Result<RefundQuoteDto>> GetCancellationQuoteAsync(Guid reservationId, CancellationToken cancellationToken);
}

public interface IReservationQueryService
{
    /// <summary>Oturum sahibinin rezervasyonları, yeniden eskiye. Asistanın <c>get_my_reservations</c> aracı da bunu çağırır.</summary>
    Task<PagedResult<ReservationDto>> ListMineAsync(ReservationListQuery query, CancellationToken cancellationToken);

    /// <summary>Belirli bir kullanıcının rezervasyonları (HTTP'den bağımsız çağrı için).</summary>
    Task<PagedResult<ReservationDto>> ListForUserAsync(Guid userId, ReservationListQuery query, CancellationToken cancellationToken);

    /// <summary>Sahibi, o seferin firmasının yöneticisi ya da Admin görebilir; diğerleri için <c>reservation.not_found</c>.</summary>
    Task<Result<ReservationDto>> GetByIdAsync(Guid reservationId, CancellationToken cancellationToken);

    /// <summary>Firma yöneticisi kendi firmasının, Admin tüm firmaların rezervasyonlarını listeler.</summary>
    Task<Result<PagedResult<ReservationDto>>> ListForCompanyAsync(AdminReservationListQuery query, CancellationToken cancellationToken);
}

/// <summary>
/// Süresi dolan taslak ve ödeme bekleyen rezervasyonları kapatır, koltuklarını serbest bırakır. Arka plan işi
/// (başka oturum) bunu düzenli çağırır. Doğruluk bu işe bağlı değildir: süresi geçmiş tutma, okuma ve yeni tutma
/// isteklerinde zaten boş sayılır (<c>TripSeat.IsAvailableAt</c>); bu servis yalnızca kayıtları toparlar.
/// </summary>
public interface IReservationExpirationService
{
    /// <returns>Kapatılan rezervasyon sayısı.</returns>
    Task<int> ExpireDueAsync(int batchSize, CancellationToken cancellationToken);
}
