using System.Linq.Expressions;
using TripWise.Domain.Trips;

namespace TripWise.Application.Features.Trips;

internal static class TripSeatAvailability
{
    /// <summary>
    /// "Şu an alınabilir" koşulu: boş, ya da tutulmuş ama tutma süresi dolmuş. Alan kuralı
    /// <see cref="TripSeat.IsAvailableAt"/> ile aynıdır; orada nesne üzerinde, burada SQL'e çevrilecek biçimde.
    /// </summary>
    // Expression<Func<...>>: derlenmiş kod değil, kodun "ağacı". EF Core bu ağacı okuyup SQL'e çevirir;
    // düz bir Func (lambda) verseydik süzme SQL'de değil bellekte yapılırdı.
    public static Expression<Func<TripSeat, bool>> IsAvailableAt(DateTime utcNow) =>
        seat => seat.Status == TripSeatStatus.Available
            || (seat.Status == TripSeatStatus.Held && seat.HeldUntil <= utcNow);
}
