using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using TripWise.Infrastructure.Persistence;
using TripWise.IntegrationTests.Infrastructure;

namespace TripWise.IntegrationTests.Persistence;

/// <summary>
/// api-catalog'un eklediği migration'lar (rapor view/procedure'ü ve arama indeksleri) boş veritabanına uygulanır,
/// <c>Down</c> ile geri alınır ve yeniden uygulanabilir.
/// </summary>
[Collection(IntegrationTestGroup.Name)]
public sealed class CatalogMigrationTests(TripWiseApiFactory factory)
{
    private const string InitialMigration = "InitialCreate";
    private static readonly DateTimeOffset Now = new(2026, 12, 26, 9, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Catalog_migrations_apply_roll_back_and_reapply()
    {
        await using var fresh = new FreshDatabase(factory, seedDays: 1, Now);
        await using var scope = fresh.NewScope();
        var db = scope.ServiceProvider.GetRequiredService<TripWiseDbContext>();

        // IMigrator: "dotnet ef database update <hedef>" komutunun kod karşılığı; belirli bir migration'a
        // ileri ya da geri gider (geri giderken aradaki migration'ların Down metotları çalışır).
        var migrator = db.GetService<IMigrator>();

        await db.Database.MigrateAsync(Ct);
        var applied = await ObjectsAsync(db);

        Assert.True(applied.View);
        Assert.True(applied.Procedure);
        Assert.True(applied.TripIndexIncludesPrice);
        Assert.True(applied.TripSeatIndexIncludesSeat);

        await migrator.MigrateAsync(InitialMigration, Ct);
        var rolledBack = await ObjectsAsync(db);

        Assert.False(rolledBack.View);
        Assert.False(rolledBack.Procedure);
        Assert.False(rolledBack.TripIndexIncludesPrice);
        Assert.False(rolledBack.TripSeatIndexIncludesSeat);
        Assert.Equal([InitialMigration], (await db.Database.GetAppliedMigrationsAsync(Ct)).Select(id => id[(id.IndexOf('_', StringComparison.Ordinal) + 1)..]));

        // Geri alınan şema hâlâ kullanılabilir: seed çalışır (tablolar ve eski indeksler yerinde).
        await scope.ServiceProvider.GetRequiredService<TripWise.Infrastructure.Persistence.Seed.DatabaseSeeder>().SeedAsync(Ct);

        await migrator.MigrateAsync(cancellationToken: Ct);
        Assert.Equal(applied, await ObjectsAsync(db));
        Assert.Empty(await db.Database.GetPendingMigrationsAsync(Ct));
        Assert.False(db.Database.HasPendingModelChanges());

        // Procedure dolu veriyle çalışıyor.
        var reader = scope.ServiceProvider.GetRequiredService<TripWise.Application.Features.Reports.IRouteOccupancyReportReader>();
        var routes = await reader.ReadAsync(Now.UtcDateTime.AddDays(-1), Now.UtcDateTime.AddDays(2), companyId: null, Ct);
        Assert.Equal(20, routes.Count);
    }

    private static async Task<SchemaObjects> ObjectsAsync(TripWiseDbContext db)
    {
        var view = await ScalarAsync(db, $"SELECT COUNT(*) AS Value FROM sys.views WHERE name = 'vw_TripOccupancy'");
        var procedure = await ScalarAsync(db, $"SELECT COUNT(*) AS Value FROM sys.procedures WHERE name = 'usp_GetRouteOccupancyReport'");
        var tripInclude = await ScalarAsync(db, $"""
            SELECT COUNT(*) AS Value
            FROM sys.indexes i
            JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id AND ic.is_included_column = 1
            JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
            WHERE i.object_id = OBJECT_ID('Trips') AND i.name = 'IX_Trips_RouteId_DepartureAt' AND c.name = 'BasePrice'
            """);
        var seatInclude = await ScalarAsync(db, $"""
            SELECT COUNT(*) AS Value
            FROM sys.indexes i
            JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id AND ic.is_included_column = 1
            JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
            WHERE i.object_id = OBJECT_ID('TripSeats') AND i.name = 'IX_TripSeats_TripId_Status' AND c.name = 'SeatId'
            """);

        return new SchemaObjects(view == 1, procedure == 1, tripInclude == 1, seatInclude == 1);
    }

    private static Task<int> ScalarAsync(TripWiseDbContext db, FormattableString sql) => db.Database.SqlQuery<int>(sql).SingleAsync(Ct);

    private sealed record SchemaObjects(bool View, bool Procedure, bool TripIndexIncludesPrice, bool TripSeatIndexIncludesSeat);
}
