using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using TripWise.Infrastructure.Persistence;
using TripWise.IntegrationTests.Infrastructure;

namespace TripWise.IntegrationTests.Persistence;

/// <summary>
/// The migrations added by api-catalog (the report view/procedure and the search indexes) are applied to an empty database,
/// reverted with <c>Down</c>, and can be applied again.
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

        // IMigrator: the code equivalent of the "dotnet ef database update <target>" command; it moves forward or back
        // to a specific migration (when going back, the Down methods of the migrations in between run).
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

        Assert.Equal(0, await ScalarAsync(db, $"SELECT COUNT(*) AS Value FROM sys.columns WHERE name = 'RowVersion' AND object_id IN (OBJECT_ID('Trips'), OBJECT_ID('Buses'), OBJECT_ID('Routes'), OBJECT_ID('Companies'))"));

        await migrator.MigrateAsync(cancellationToken: Ct);
        Assert.Equal(applied, await ObjectsAsync(db));
        Assert.Equal(4, await ScalarAsync(db, $"SELECT COUNT(*) AS Value FROM sys.columns WHERE name = 'RowVersion' AND object_id IN (OBJECT_ID('Trips'), OBJECT_ID('Buses'), OBJECT_ID('Routes'), OBJECT_ID('Companies'))"));
        Assert.Empty(await db.Database.GetPendingMigrationsAsync(Ct));
        Assert.False(db.Database.HasPendingModelChanges());

        // The rebuilt schema is usable: the seed runs. (The seed writes with the current model; it is not run on the
        // reverted schema because the RowVersion columns do not exist there.)
        await scope.ServiceProvider.GetRequiredService<TripWise.Infrastructure.Persistence.Seed.DatabaseSeeder>().SeedAsync(Ct);

        // The procedure works with populated data.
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
