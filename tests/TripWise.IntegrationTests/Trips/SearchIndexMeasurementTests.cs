using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using TripWise.Application.Common.Time;
using TripWise.Application.Features.Trips;
using TripWise.Infrastructure.Persistence;
using TripWise.Infrastructure.Persistence.Seed;
using TripWise.IntegrationTests.Infrastructure;
using TripWise.IntegrationTests.Persistence;

namespace TripWise.IntegrationTests.Trips;

/// <summary>
/// Index measurement of the search queries: the same search is run before and after the migration that adds the covering
/// indexes; logical reads per query are compared through <c>sys.dm_exec_query_stats</c>.
/// The result is written to the test output and to <c>search-index-measurement.txt</c>; the table in the interview note
/// was taken from here. The test is also a safeguard: it breaks if the indexes become useless.
/// </summary>
[Collection(IntegrationTestGroup.Name)]
public sealed class SearchIndexMeasurementTests(TripWiseApiFactory factory, ITestOutputHelper output)
{
    /// <summary>The migration right before the index migration: the "before" state.</summary>
    private const string MigrationBeforeIndexes = "AddRouteOccupancyReport";
    private const int Days = 30;

    private const string TripCountQuery = "1 Sefer sayımı (COUNT)";
    private const string TripPageQuery = "2 Sefer sayfası (Trips + JOIN'ler)";
    private const string SeatCountQuery = "3 Koltuk sayıları (TripSeats GROUP BY)";
    private const string AmenityQuery = "4 Olanaklar (Buses)";

    private static readonly DateTimeOffset Now = new(2026, 12, 26, 9, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Covering_indexes_reduce_logical_reads_of_trip_search()
    {
        await using var fresh = new FreshDatabase(factory, Days, Now);

        // Data: a 30-day seed on the current schema (900 trips, 38,640 trip seats). Because the seed writes with the current model,
        // all migrations are applied first; for the "before" state the schema is reverted afterwards (the data stays the same).
        await using (var scope = fresh.NewScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TripWiseDbContext>();
            await db.GetService<IMigrator>().MigrateAsync(cancellationToken: Ct);
            await scope.ServiceProvider.GetRequiredService<DatabaseSeeder>().SeedAsync(Ct);
        }

        // "Before": the index migration and those after it are reverted (Down). The search does not touch these columns.
        await using (var scope = fresh.NewScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TripWiseDbContext>();
            await db.GetService<IMigrator>().MigrateAsync(MigrationBeforeIndexes, Ct);
        }

        var before = await MeasureAsync(fresh);

        // "After": the reverted migrations are applied again; the data is the same.
        await using (var scope = fresh.NewScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TripWiseDbContext>();
            await db.GetService<IMigrator>().MigrateAsync(cancellationToken: Ct);
        }

        var after = await MeasureAsync(fresh);

        var report = Format(before, after);
        output.WriteLine(report);
        await File.WriteAllTextAsync(Path.Combine(AppContext.BaseDirectory, "search-index-measurement.txt"), report, Ct);

        Assert.Equal(before.TripCount, after.TripCount);
        Assert.True(after.Reads(SeatCountQuery) < before.Reads(SeatCountQuery), report);
        Assert.True(after.Reads(TripPageQuery) <= before.Reads(TripPageQuery), report);
        Assert.True(after.TotalReads < before.TotalReads, report);
    }

    private static async Task<Measurement> MeasureAsync(FreshDatabase fresh)
    {
        await using var scope = fresh.NewScope();
        var db = scope.ServiceProvider.GetRequiredService<TripWiseDbContext>();
        var search = scope.ServiceProvider.GetRequiredService<ITripSearchService>();
        var query = new TripSearchQuery { Origin = "İzmir", Destination = "Ankara", Date = TurkeyTime.Today(fresh.Clock).AddDays(10) };

        await db.Database.ExecuteSqlRawAsync("UPDATE STATISTICS dbo.Trips; UPDATE STATISTICS dbo.TripSeats;", Ct);

        // This database's plan cache is cleared: the counters read below belong only to the search about to run.
        await db.Database.ExecuteSqlRawAsync("ALTER DATABASE SCOPED CONFIGURATION CLEAR PROCEDURE_CACHE;", Ct);

        var usageBefore = await IndexUsageAsync(db);
        var page = await search.SearchAsync(query, Ct);
        var usageAfter = await IndexUsageAsync(db);

        // sys.dm_exec_query_stats: execution counters for each query plan in the cache. last_logical_reads is the number of
        // 8 KB pages the query read in its last execution (the same measure as the value SET STATISTICS IO reports).
        // The dbid filter takes only the queries in this test's database; other tests on the server do not interfere.
        var statements = await db.Database
            .SqlQuery<StatementReadsRow>($"""
                SELECT st.text AS Text, qs.last_logical_reads AS Reads
                FROM sys.dm_exec_query_stats AS qs
                CROSS APPLY sys.dm_exec_sql_text(qs.sql_handle) AS st
                CROSS APPLY sys.dm_exec_plan_attributes(qs.plan_handle) AS pa
                WHERE pa.attribute = 'dbid' AND CAST(pa.value AS int) = DB_ID()
                """)
            .ToListAsync(Ct);

        var reads = new Dictionary<string, long>(StringComparer.Ordinal);

        foreach (var statement in statements)
        {
            if (Label(statement.Text) is { } label)
            {
                reads[label] = reads.GetValueOrDefault(label) + statement.Reads;
            }
        }

        Assert.True(reads.Count > 0, $"Arama sorguları plan önbelleğinde bulunamadı. Bulunan ifadeler: {string.Join(" | ", statements.Select(x => x.Text))}");

        var usedIndexes = usageAfter
            .Select(u => (u.Key, Seeks: u.Value.Seeks - usageBefore.GetValueOrDefault(u.Key).Seeks, Scans: u.Value.Scans - usageBefore.GetValueOrDefault(u.Key).Scans, Lookups: u.Value.Lookups - usageBefore.GetValueOrDefault(u.Key).Lookups))
            .Where(u => u.Seeks + u.Scans + u.Lookups > 0)
            .OrderBy(u => u.Key, StringComparer.Ordinal)
            .Select(u => $"{u.Key}: seek {u.Seeks}, scan {u.Scans}, lookup {u.Lookups}")
            .ToList();

        return new Measurement(page.Items.Count, reads, usedIndexes);
    }

    /// <summary>Recognizes the search's four queries from their text; <c>null</c> for statements that do not belong to the search (system queries).</summary>
    private static string? Label(string sql)
    {
        if (sql.Contains("sys.", StringComparison.Ordinal) || !sql.Contains("SELECT", StringComparison.Ordinal))
        {
            return null;
        }

        if (sql.Contains("[TripSeats]", StringComparison.Ordinal))
        {
            return SeatCountQuery;
        }

        if (sql.Contains("[Trips]", StringComparison.Ordinal))
        {
            return sql.Contains("COUNT(*)", StringComparison.Ordinal) ? TripCountQuery : TripPageQuery;
        }

        return sql.Contains("[Buses]", StringComparison.Ordinal) ? AmenityQuery : null;
    }

    /// <summary>Usage counters per index (seek / scan / key lookup); the difference between two snapshots gives the indexes the query used.</summary>
    private static async Task<Dictionary<string, (long Seeks, long Scans, long Lookups)>> IndexUsageAsync(TripWiseDbContext db)
    {
        var rows = await db.Database
            .SqlQuery<IndexUsageRow>($"""
                SELECT CONCAT(OBJECT_NAME(i.object_id), '.', i.name) AS IndexName,
                       COALESCE(u.user_seeks, 0) AS Seeks, COALESCE(u.user_scans, 0) AS Scans, COALESCE(u.user_lookups, 0) AS Lookups
                FROM sys.indexes AS i
                LEFT JOIN sys.dm_db_index_usage_stats AS u
                    ON u.object_id = i.object_id AND u.index_id = i.index_id AND u.database_id = DB_ID()
                WHERE OBJECT_NAME(i.object_id) IN ('Trips', 'TripSeats', 'Seats', 'Routes', 'Stations', 'Companies', 'Buses')
                """)
            .ToListAsync(Ct);

        return rows.ToDictionary(r => r.IndexName, r => (r.Seeks, r.Scans, r.Lookups));
    }

    private static string Format(Measurement before, Measurement after)
    {
        var text = new StringBuilder();
        text.AppendLine(CultureInfo.InvariantCulture, $"Arama: İzmir→Ankara, tek gün, süzgeçsiz; {before.TripCount} sefer döndü; veri: {Days} günlük seed.");
        text.AppendLine("Sorgu | mantıksal okuma (önce) | mantıksal okuma (sonra)");

        foreach (var table in before.ReadsByTable.Keys.Union(after.ReadsByTable.Keys).Order(StringComparer.Ordinal))
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"{table} | {before.Reads(table)} | {after.Reads(table)}");
        }

        text.AppendLine(CultureInfo.InvariantCulture, $"TOPLAM | {before.TotalReads} | {after.TotalReads}");
        text.AppendLine("Kullanılan indeksler (önce):");
        before.UsedIndexes.ForEach(line => text.AppendLine("  " + line));
        text.AppendLine("Kullanılan indeksler (sonra):");
        after.UsedIndexes.ForEach(line => text.AppendLine("  " + line));
        return text.ToString();
    }

    private sealed record Measurement(int TripCount, Dictionary<string, long> ReadsByTable, List<string> UsedIndexes)
    {
        public long TotalReads => ReadsByTable.Values.Sum();

        public long Reads(string table) => ReadsByTable.GetValueOrDefault(table);
    }

    private sealed record StatementReadsRow
    {
        public string Text { get; init; } = null!;

        public long Reads { get; init; }
    }

    // SqlQuery<T> maps columns by property name; hence init properties instead of a positional record.
    private sealed record IndexUsageRow
    {
        public string IndexName { get; init; } = null!;

        public long Seeks { get; init; }

        public long Scans { get; init; }

        public long Lookups { get; init; }
    }
}
