using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;
using TripWise.Application.Common.DependencyInjection;

namespace TripWise.Infrastructure.Caching;

/// <summary>
/// Redis bağlantısı. <see cref="IConnectionMultiplexer"/> tek örnektir (singleton) ve iş parçacığı güvenlidir;
/// komut çalıştırmak için <c>multiplexer.GetDatabase()</c> çağrılır.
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

            // Redis açılışta ulaşılamazsa uygulama çökmesin; bağlantı arka planda yeniden denenir
            // ve durum /health/ready üzerinden görülür.
            options.AbortOnConnectFail = false;
            return ConnectionMultiplexer.Connect(options);
        });

        services.AddHealthChecks().AddCheck<RedisHealthCheck>("redis", tags: [HealthTags.Ready]);
    }
}
