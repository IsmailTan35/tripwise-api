using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StackExchange.Redis;
using TripWise.Application.Features.Reservations;

namespace TripWise.Infrastructure.Reservations;

/// <summary>
/// Short-lived seat lock with Redis. For a single seat the work is the <c>SET key token NX PX duration</c> command:
/// <c>NX</c> "write only if the key does not exist" (atomic test-and-set), <c>PX</c> "delete automatically after this many ms".
/// With several seats either all or none must be taken; that is why the commands run inside a Lua script
/// (Redis executes a script as one unit, with no other command in between).
/// </summary>
internal sealed partial class RedisSeatHoldLock(
    IConnectionMultiplexer redis,
    IOptions<SeatLockOptions> options,
    ILogger<RedisSeatHoldLock> logger) : ISeatHoldLock
{
    // All are checked first; if even one is taken, none is written. KEYS: seat keys, ARGV[1]: token, ARGV[2]: ms.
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

    // Safe release: the key is deleted only if its value is OUR token. With a plain DEL we could accidentally delete
    // a lock that expired and passed to someone else. It is a script so that "read, compare, delete" is atomic.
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

        // Without a connection the command should not be queued and wait for the timeout; "unavailable" is reported right away.
        if (!redis.IsConnected)
        {
            return Unavailable;
        }

        // The {…} in the key: in Redis Cluster all seat keys of the same trip land on the same node (hash tag);
        // a multi-key script only works this way. It has no effect on a single node.
        var keys = seatNumbers.Select(number => (RedisKey)$"tripwise:seat-lock:{{{tripId:N}}}:{number}").ToArray();

        // The token identifies the lock's owner; it must be unguessable.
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
            // A lock that could not be released is not a problem: it drops by itself when it expires.
            LogReleaseFailed(logger, exception);
        }
    }

    private sealed class AcquiredLease(RedisSeatHoldLock owner, RedisKey[] keys, string token) : ISeatLockLease
    {
        private int _released;

        public SeatLockStatus Status => SeatLockStatus.Acquired;

        // Interlocked.Exchange: the atomic "take the old value, write the new one" operation; even if DisposeAsync
        // is called twice, the release command is sent once.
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
