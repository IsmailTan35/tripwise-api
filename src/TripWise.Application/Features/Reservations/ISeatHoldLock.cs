namespace TripWise.Application.Features.Reservations;

public enum SeatLockStatus
{
    /// <summary>Kilit alındı; kiralama (lease) bırakılana ya da süresi dolana kadar bu koltuklar bizde.</summary>
    Acquired,

    /// <summary>Koltuklardan en az biri şu anda başka bir isteğin elinde.</summary>
    Busy,

    /// <summary>Kilit servisine (Redis) ulaşılamadı. Çağıran, veritabanı korumasına güvenerek devam eder.</summary>
    Unavailable,
}

/// <summary>
/// Alınmış (ya da alınamamış) kilit. <c>await using</c> ile kullanılır: blok bitince kilit bırakılır.
/// </summary>
public interface ISeatLockLease : IAsyncDisposable
{
    SeatLockStatus Status { get; }
}

/// <summary>
/// Koltuk tutmanın ilk katmanı: aynı koltuklara aynı anda gelen isteklerden yalnızca birini veritabanına bırakan
/// kısa ömürlü kilit. Doğruluğu bu kilit <b>sağlamaz</b> (süresi dolabilir, Redis çökebilir); son söz
/// <c>TripSeat.RowVersion</c> denetimindedir. Kilidin işi, kaybedeceği belli istekleri veritabanına hiç
/// uğratmadan hızlıca reddetmektir. Uygulaması Infrastructure'dadır (Redis <c>SET NX PX</c>).
/// </summary>
public interface ISeatHoldLock
{
    /// <summary>Verilen koltukların tümünü kilitler ya da hiçbirini (kısmi kilit kalmaz).</summary>
    Task<ISeatLockLease> TryAcquireAsync(Guid tripId, IReadOnlyCollection<int> seatNumbers, CancellationToken cancellationToken);
}
