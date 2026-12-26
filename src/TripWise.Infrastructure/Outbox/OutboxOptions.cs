namespace TripWise.Infrastructure.Outbox;

/// <summary>Settings of the outbox job (<c>Jobs:Outbox</c>). Durations are in <c>hh:mm:ss</c> format.</summary>
public sealed class OutboxOptions
{
    public const string SectionName = "Jobs:Outbox";

    public bool Enabled { get; init; } = true;

    /// <summary>Queue polling interval. It means an e-mail goes out with at most this much delay.</summary>
    public TimeSpan Interval { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>Maximum number of messages claimed in one round.</summary>
    public int BatchSize { get; init; } = 10;

    /// <summary>
    /// Lease duration: once a processor claims a message, it is invisible to other processors for this long. If the
    /// processor crashes, the message becomes visible again by itself when the time is up. Must be longer than
    /// <c>BatchSize × Smtp:TimeoutMilliseconds</c>; otherwise the lease expires in a slow round and the same message is sent a second time.
    /// </summary>
    public TimeSpan Lease { get; init; } = TimeSpan.FromMinutes(2);

    /// <summary>A message that still cannot be sent after this many attempts is marked as permanently failed.</summary>
    public int MaxAttempts { get; init; } = 8;

    /// <summary>The wait before the first retry; doubles on every attempt (exponential backoff).</summary>
    public TimeSpan RetryBaseDelay { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>Upper limit of the wait.</summary>
    public TimeSpan RetryMaxDelay { get; init; } = TimeSpan.FromMinutes(15);
}
