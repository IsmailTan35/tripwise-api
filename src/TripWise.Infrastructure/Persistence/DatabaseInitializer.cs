using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TripWise.Infrastructure.Persistence.Seed;

namespace TripWise.Infrastructure.Persistence;

/// <summary>Açılışta veritabanını hazırlar: bekleyen migration'ları uygular, ardından örnek veriyi ekler.</summary>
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
            // MigrateAsync, veritabanı yoksa oluşturur ve __EFMigrationsHistory tablosunda olmayan
            // migration'ları sırayla çalıştırır. Zaten güncelse hiçbir şey yapmaz.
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
    /// <summary>Program.cs'ten çağrılır. Scoped servisler için kısa ömürlü bir kapsam açar.</summary>
    public static async Task InitializeDatabaseAsync(this IServiceProvider services, CancellationToken cancellationToken = default)
    {
        // "await using": kapsam, blok bitince asenkron olarak kapatılır (TypeScript'teki "await using" ile aynı fikir).
        await using var scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<DatabaseInitializer>().InitializeAsync(cancellationToken);
    }
}
