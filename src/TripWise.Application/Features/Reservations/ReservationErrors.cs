using TripWise.Application.Common.Results;

namespace TripWise.Application.Features.Reservations;

public static class ReservationErrors
{
    public static AppError NotFound(Guid id) =>
        AppError.NotFound("reservation.not_found", $"Rezervasyon bulunamadı: {id}");

    public static AppError TooManySeats() => AppError.BusinessRule(
        "reservation.too_many_seats",
        $"Bir rezervasyonda en fazla {ReservationRules.MaxSeatsPerReservation} koltuk seçilebilir.");

    public static AppError TripNotOnSale() => AppError.BusinessRule(
        "reservation.trip_not_on_sale",
        "Bu sefer satışa açık değil (kalkmış, iptal edilmiş ya da 30 günlük satış ufkunun dışında).");

    public static AppError SeatNotFound(IEnumerable<int> seatNumbers) => AppError.BusinessRule(
        "reservation.seat_not_found",
        $"Bu seferde şu numaralı koltuk yok: {string.Join(", ", seatNumbers)}");

    /// <summary>The seat is sold or held by someone else. 409: the request is correct, it conflicts with the resource's current state.</summary>
    public static AppError SeatsUnavailable(IEnumerable<int> seatNumbers) => AppError.Conflict(
        "reservation.seats_unavailable",
        $"Şu koltuklar artık uygun değil: {string.Join(", ", seatNumbers)}. Lütfen başka koltuk seçin.");

    /// <summary>The seat is being processed by another request at this very moment (the short lock is taken, or repeated conflicts).</summary>
    public static AppError SeatsBusy() => AppError.Conflict(
        "reservation.seats_busy",
        "Seçtiğiniz koltuklardan biri şu anda başka bir işlemde. Koltuk haritasını yenileyip yeniden deneyin.");

    /// <summary>
    /// 409, not 410: the reservation record still exists and can be read (its status is <c>Expired</c>); saying "the
    /// resource is permanently gone" would be wrong. The request conflicts with the resource's current state.
    /// </summary>
    public static AppError Expired() => AppError.Conflict(
        "reservation.expired",
        "Rezervasyonun süresi doldu ve koltuklar serbest bırakıldı. Lütfen yeniden koltuk seçin.");

    public static AppError NotDraft() => AppError.Conflict(
        "reservation.not_draft",
        "Yalnızca taslak rezervasyon onaylanabilir.");

    public static AppError PassengersMismatch() => AppError.BusinessRule(
        "reservation.passengers_mismatch",
        "Rezervasyondaki her koltuk için tam bir yolcu girilmelidir.");

    public static AppError NotCancellable() => AppError.Conflict(
        "reservation.not_cancellable",
        "Rezervasyon zaten iptal edilmiş ya da süresi dolmuş.");

    public static AppError TripDeparted() => AppError.BusinessRule(
        "reservation.trip_departed",
        "Sefer kalktıktan sonra bilet iptal edilemez.");

    public static AppError RefundPolicyMissing() => AppError.BusinessRule(
        "reservation.refund_policy_missing",
        "Bu firma için iade kuralı tanımlı değil; iptal için firmaya başvurun.");

    public static AppError RefundFailed() => AppError.Unavailable(
        "reservation.refund_failed",
        "İade şu anda yapılamadı; rezervasyon iptal edilmedi. Lütfen biraz sonra yeniden deneyin.");

    public static AppError ChangedConcurrently() => AppError.Conflict(
        "concurrency.conflict",
        "Rezervasyon bu sırada başka bir işlem tarafından değiştirildi. Lütfen yeniden deneyin.");
}
