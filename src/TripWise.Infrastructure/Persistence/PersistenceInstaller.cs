using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TripWise.Application.Common.DependencyInjection;
using TripWise.Application.Common.Persistence;
using TripWise.Infrastructure.Persistence.Seed;

namespace TripWise.Infrastructure.Persistence;

internal sealed class PersistenceInstaller : IServiceInstaller
{
    /// <summary>SQL Server 2025's compatibility level; EF Core can use this level's SQL features (vector, json).</summary>
    public const int SqlServer2025CompatibilityLevel = 170;

    public void Install(IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<DatabaseOptions>().BindConfiguration(DatabaseOptions.SectionName);
        services.AddOptions<SeedOptions>().BindConfiguration(SeedOptions.SectionName);

        // The connection string is read when the DbContext is first created, not at registration time;
        // integration tests can supply it after the container has started.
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

        // The Application layer knows the DbContext only through its interface; both are the same (scoped) instance.
        services.AddScoped<IApplicationDbContext>(provider => provider.GetRequiredService<TripWiseDbContext>());

        services.AddScoped<DatabaseSeeder>();
        services.AddScoped<DatabaseInitializer>();

        services.AddHealthChecks().AddDbContextCheck<TripWiseDbContext>("sqlserver", tags: [HealthTags.Ready]);
    }
}
