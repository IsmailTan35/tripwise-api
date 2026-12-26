namespace TripWise.Infrastructure.Outbox;

internal static class OutboxBackoff
{
    /// <summary>
    /// Exponential backoff: after failed attempt number <paramref name="attempt"/> the wait is
    /// <c>base × 2^(attempt-1)</c>, never above the upper limit. With the defaults: 10 s, 20 s, 40 s, 80 s,
    /// 160 s, 320 s, 640 s. Retrying at a fixed interval chokes a downed server again as it comes back up; growing
    /// the interval gives it room to breathe, and short outages are still overcome quickly.
    /// </summary>
    public static TimeSpan DelayAfter(int attempt, TimeSpan baseDelay, TimeSpan maxDelay)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(attempt, 1);

        // The exponent is capped: multiplying by 2^60 overflows TimeSpan.
        var factor = Math.Pow(2, Math.Min(attempt - 1, 30));
        var delay = baseDelay.TotalMilliseconds * factor;

        return delay >= maxDelay.TotalMilliseconds ? maxDelay : TimeSpan.FromMilliseconds(delay);
    }
}
