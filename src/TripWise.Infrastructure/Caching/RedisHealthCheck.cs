using Microsoft.Extensions.Diagnostics.HealthChecks;
using StackExchange.Redis;

namespace TripWise.Infrastructure.Caching;

internal sealed class RedisHealthCheck(IConnectionMultiplexer multiplexer) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            var latency = await multiplexer.GetDatabase().PingAsync();
            return HealthCheckResult.Healthy($"PING {latency.TotalMilliseconds:0.#} ms");
        }
        catch (RedisException exception)
        {
            return HealthCheckResult.Unhealthy("Redis'e ulaşılamıyor.", exception);
        }
    }
}
