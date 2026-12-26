namespace TripWise.Application.Features.Reservations;

/// <summary>
/// Rezervasyon iş kuralları. Kaynağı <c>docs/policies/tripwise-odeme-rezervasyon.md</c> belgesidir; kod belgeye uyar.
/// </summary>
public static class ReservationRules
{
    /// <summary>Tek rezervasyonda en çok koltuk.</summary>
    public const int MaxSeatsPerReservation = 5;

    /// <summary>Koltuk tutma süresi. Onay ve ödeme bu süre içinde bitmelidir; başarısız ödeme süreyi uzatmaz.</summary>
    public static readonly TimeSpan HoldDuration = TimeSpan.FromMinutes(10);
}
