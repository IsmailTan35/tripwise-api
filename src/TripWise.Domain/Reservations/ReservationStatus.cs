namespace TripWise.Domain.Reservations;

public enum ReservationStatus
{
    /// <summary>Taslak: asistanın ya da kullanıcının hazırladığı, henüz ödemeye gönderilmemiş rezervasyon.</summary>
    Draft = 1,
    PendingPayment = 2,
    Confirmed = 3,
    Cancelled = 4,
    Expired = 5,
}
