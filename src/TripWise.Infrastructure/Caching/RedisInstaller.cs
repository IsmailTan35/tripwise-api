using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;
using TripWise.Application.Common.DependencyInjection;

namespace TripWise.Infrastructure.Caching;

/// <summary>
/// Redis connection. <see cref="IConnectionMultiplexer"/> is a singleton and is thread-safe;
/// call <c>multiplexer.GetDatabase()</c> to run commands.
/// </summary>
internal sealed class RedisInstaller : IServiceInstaller
{
    public const string ConnectionStringName = "Redis";

    public void Install(IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<IConnectionMultiplexer>(provider =>
        {
            var connectionString = provider.GetRequiredService<IConfiguration>().GetConnectionString(ConnectionStringName);

            if (string.IsNullOrWhiteSpace(connectionString))
            {
                throw new InvalidOperationException("ConnectionStrings:Redis ayarlanmamış. .env.example dosyasına bakın.");
            }

            var options = ConfigurationOptions.Parse(connectionString);

            // The application must not crash if Redis is unreachable at startup; the connection is retried
            // in the background and the state is visible via /health/ready.
            options.AbortOnConnectFail = false;
            return ConnectionMultiplexer.Connect(options);
        });

        services.AddHealthChecks().AddCheck<RedisHealthCheck>("redis", tags: [HealthTags.Ready]);
    }
}
