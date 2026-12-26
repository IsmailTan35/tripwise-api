using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TripWise.Infrastructure.Persistence.Seed;

namespace TripWise.Infrastructure.Persistence;

/// <summary>Prepares the database at startup: applies pending migrations, then adds the sample data.</summary>
public sealed partial class DatabaseInitializer(
    TripWiseDbContext db,
    DatabaseSeeder seeder,
    IOptions<DatabaseOptions> databaseOptions,
    IOptions<SeedOptions> seedOptions,
    ILogger<DatabaseInitializer> logger)
{
    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (databaseOptions.Value.MigrateOnStartup)
        {
            // MigrateAsync creates the database if it does not exist and runs, in order, the migrations
            // missing from the __EFMigrationsHistory table. If already up to date it does nothing.
            await db.Database.MigrateAsync(cancellationToken);
            LogMigrated(logger);
        }

        if (seedOptions.Value.Enabled)
        {
            await seeder.SeedAsync(cancellationToken);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Veritabanı migration'ları uygulandı.")]
    private static partial void LogMigrated(ILogger logger);
}

public static class DatabaseInitializerExtensions
{
    /// <summary>Called from Program.cs. Opens a short-lived scope for the scoped services.</summary>
    public static async Task InitializeDatabaseAsync(this IServiceProvider services, CancellationToken cancellationToken = default)
    {
        // "await using": the scope is disposed asynchronously when the block ends (same idea as "await using" in TypeScript).
        await using var scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<DatabaseInitializer>().InitializeAsync(cancellationToken);
    }
}
