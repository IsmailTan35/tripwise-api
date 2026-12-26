using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TripWise.Application.Common.DependencyInjection;
using TripWise.Application.Common.Persistence;
using TripWise.Infrastructure.Persistence.Seed;

namespace TripWise.Infrastructure.Persistence;

internal sealed class PersistenceInstaller : IServiceInstaller
{
    /// <summary>SQL Server 2025'in uyumluluk düzeyi; EF Core bu düzeyin SQL özelliklerini (vector, json) kullanabilir.</summary>
    public const int SqlServer2025CompatibilityLevel = 170;

    public void Install(IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<DatabaseOptions>().BindConfiguration(DatabaseOptions.SectionName);
        services.AddOptions<SeedOptions>().BindConfiguration(SeedOptions.SectionName);

        // Bağlantı dizesi kayıt anında değil, DbContext ilk oluşturulurken okunur;
        // entegrasyon testleri dizeyi konteyner ayağa kalktıktan sonra verebilir.
        services.AddDbContext<TripWiseDbContext>((provider, options) =>
        {
            var connectionString = provider.GetRequiredService<IConfiguration>()
                .GetConnectionString(DatabaseOptions.ConnectionStringName);

            if (string.IsNullOrWhiteSpace(connectionString))
            {
                throw new InvalidOperationException("ConnectionStrings:SqlServer ayarlanmamış. .env.example dosyasına bakın.");
            }

            options.UseSqlServer(connectionString, sql => sql.UseCompatibilityLevel(SqlServer2025CompatibilityLevel));
        });

        // Application katmanı DbContext'i yalnızca arayüzüyle tanır; ikisi aynı (scoped) örnektir.
        services.AddScoped<IApplicationDbContext>(provider => provider.GetRequiredService<TripWiseDbContext>());

        services.AddScoped<DatabaseSeeder>();
        services.AddScoped<DatabaseInitializer>();

        services.AddHealthChecks().AddDbContextCheck<TripWiseDbContext>("sqlserver", tags: [HealthTags.Ready]);
    }
}
