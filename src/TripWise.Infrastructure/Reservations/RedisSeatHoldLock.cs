using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StackExchange.Redis;
using TripWise.Application.Features.Reservations;

namespace TripWise.Infrastructure.Reservations;

/// <summary>
/// Redis ile kısa ömürlü koltuk kilidi. Tek koltuk için yapılan iş <c>SET anahtar jeton NX PX süre</c> komutudur:
/// <c>NX</c> "yalnızca anahtar yoksa yaz" (atomik sına-ve-yaz), <c>PX</c> "şu kadar ms sonra kendiliğinden sil".
/// Birden çok koltukta ya hepsi ya hiçbiri alınmalıdır; bu yüzden komutlar bir Lua betiği içinde çalışır
/// (Redis betiği tek parça, araya başka komut girmeden yürütür).
/// </summary>
internal sealed partial class RedisSeatHoldLock(
    IConnectionMultiplexer redis,
    IOptions<SeatLockOptions> options,
    ILogger<RedisSeatHoldLock> logger) : ISeatHoldLock
{
    // Önce hepsine bakılır, biri bile doluysa hiçbiri yazılmaz. KEYS: koltuk anahtarları, ARGV[1]: jeton, ARGV[2]: ms.
    private const string AcquireScript =
        """
        for i = 1, #KEYS do
            if redis.call('EXISTS', KEYS[i]) == 1 then
                return 0
            end
        end
        for i = 1, #KEYS do
            redis.call('SET', KEYS[i], ARGV[1], 'NX', 'PX', ARGV[2])
        end
        return 1
        """;

    // Güvenli bırakma: anahtar yalnızca değeri BİZİM jetonumuzsa silinir. Düz DEL kullanılsaydı, süresi dolup
    // başkasına geçmiş bir kilidi yanlışlıkla silebilirdik. "Oku, karşılaştır, sil" atomik olsun diye betiktir.
    private const string ReleaseScript =
        """
        local released = 0
        for i = 1, #KEYS do
            if redis.call('GET', KEYS[i]) == ARGV[1] then
                released = released + redis.call('DEL', KEYS[i])
            end
        end
        return released
        """;

    private static readonly NotAcquiredLease Busy = new(SeatLockStatus.Busy);
    private static readonly NotAcquiredLease Unavailable = new(SeatLockStatus.Unavailable);

    public async Task<ISeatLockLease> TryAcquireAsync(Guid tripId, IReadOnlyCollection<int> seatNumbers, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(seatNumbers);

        // Bağlantı yoksa komut kuyruğa girip zaman aşımını beklemesin; hemen "ulaşılamıyor" denir.
        if (!redis.IsConnected)
        {
            return Unavailable;
        }

        // Anahtardaki {…}: Redis Cluster'da aynı seferin tüm koltuk anahtarları aynı düğüme düşer (hash tag);
        // çok anahtarlı betik ancak böyle çalışır. Tek düğümde etkisi yoktur.
        var keys = seatNumbers.Select(number => (RedisKey)$"tripwise:seat-lock:{{{tripId:N}}}:{number}").ToArray();

        // Jeton kilidin sahibini tanımlar; tahmin edilemez olmalıdır.
        var token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        var ttlMilliseconds = (long)TimeSpan.FromSeconds(options.Value.TtlSeconds).TotalMilliseconds;
        var timeout = TimeSpan.FromMilliseconds(options.Value.CommandTimeoutMilliseconds);

        try
        {
            var acquired = (long)await redis.GetDatabase()
                .ScriptEvaluateAsync(AcquireScript, keys, [token, ttlMilliseconds])
                .WaitAsync(timeout, cancellationToken);

            return acquired == 1 ? new AcquiredLease(this, keys, token) : Busy;
        }
        catch (Exception exception) when (exception is RedisException or TimeoutException)
        {
            LogUnavailable(logger, exception);
            return Unavailable;
        }
    }

    private async ValueTask ReleaseAsync(RedisKey[] keys, string token)
    {
        try
        {
            await redis.GetDatabase()
                .ScriptEvaluateAsync(ReleaseScript, keys, [token])
                .WaitAsync(TimeSpan.FromMilliseconds(options.Value.CommandTimeoutMilliseconds));
        }
        catch (Exception exception) when (exception is RedisException or TimeoutException)
        {
            // Bırakılamayan kilit sorun değildir: süresi dolunca kendiliğinden düşer.
            LogReleaseFailed(logger, exception);
        }
    }

    private sealed class AcquiredLease(RedisSeatHoldLock owner, RedisKey[] keys, string token) : ISeatLockLease
    {
        private int _released;

        public SeatLockStatus Status => SeatLockStatus.Acquired;

        // Interlocked.Exchange: "eski değeri al, yenisini yaz" atomik işlemi; DisposeAsync iki kez çağrılsa da
        // bırakma komutu bir kez gider.
        public ValueTask DisposeAsync() =>
            Interlocked.Exchange(ref _released, 1) == 0 ? owner.ReleaseAsync(keys, token) : ValueTask.CompletedTask;
    }

    private sealed class NotAcquiredLease(SeatLockStatus status) : ISeatLockLease
    {
        public SeatLockStatus Status { get; } = status;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Redis koltuk kilidi alınamadı (Redis'e ulaşılamıyor).")]
    private static partial void LogUnavailable(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Redis koltuk kilidi bırakılamadı; süresi dolunca kendiliğinden düşecek.")]
    private static partial void LogReleaseFailed(ILogger logger, Exception exception);
}
