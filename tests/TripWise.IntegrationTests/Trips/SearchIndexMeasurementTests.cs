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
/// Arama sorgularının indeks ölçümü: aynı arama, kapsayan (covering) indeksleri ekleyen migration'dan önce ve sonra
/// çalıştırılır; sorgu başına mantıksal okuma (logical reads) <c>sys.dm_exec_query_stats</c> üzerinden karşılaştırılır.
/// Sonuç test çıktısına ve <c>search-index-measurement.txt</c> dosyasına yazılır; mülakat notundaki tablo buradan
/// alınmıştır. Test aynı zamanda bir güvencedir: indeksler işe yaramaz hâle gelirse kırılır.
/// </summary>
[Collection(IntegrationTestGroup.Name)]
public sealed class SearchIndexMeasurementTests(TripWiseApiFactory factory, ITestOutputHelper output)
{
    /// <summary>İndeks migration'ından bir önceki migration: "önce" durumu.</summary>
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

        // Veri: güncel şemada 30 günlük seed (900 sefer, 38 640 sefer koltuğu). Seed güncel modelle yazdığı için
        // önce tüm migration'lar uygulanır; "önce" durumu için şema sonradan geri alınır (veri aynı kalır).
        await using (var scope = fresh.NewScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TripWiseDbContext>();
            await db.GetService<IMigrator>().MigrateAsync(cancellationToken: Ct);
            await scope.ServiceProvider.GetRequiredService<DatabaseSeeder>().SeedAsync(Ct);
        }

        // "Önce": indeks migration'ı ve ondan sonrakiler geri alınır (Down). Arama bu sütunlara dokunmaz.
        await using (var scope = fresh.NewScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TripWiseDbContext>();
            await db.GetService<IMigrator>().MigrateAsync(MigrationBeforeIndexes, Ct);
        }

        var before = await MeasureAsync(fresh);

        // "Sonra": geri alınan migration'lar yeniden uygulanır; veri aynıdır.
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

        // Bu veritabanının plan önbelleği boşaltılır: aşağıda okunan sayaçlar yalnızca şimdi çalışacak aramaya aittir.
        await db.Database.ExecuteSqlRawAsync("ALTER DATABASE SCOPED CONFIGURATION CLEAR PROCEDURE_CACHE;", Ct);

        var usageBefore = await IndexUsageAsync(db);
        var page = await search.SearchAsync(query, Ct);
        var usageAfter = await IndexUsageAsync(db);

        // sys.dm_exec_query_stats: önbellekteki her sorgu planı için çalışma sayaçları. last_logical_reads, sorgunun
        // son çalışmasında okuduğu 8 KB'lık sayfa sayısıdır (SET STATISTICS IO'nun raporladığı değerle aynı ölçü).
        // dbid süzgeci yalnızca bu testin veritabanındaki sorguları alır; sunucudaki diğer testler karışmaz.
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

    /// <summary>Aramanın dört sorgusunu metinlerinden tanır; aramaya ait olmayan ifadeler (sistem sorguları) için <c>null</c>.</summary>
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

    /// <summary>İndeks başına kullanım sayaçları (seek / scan / key lookup); iki anlık görüntünün farkı sorgunun kullandığı indeksleri verir.</summary>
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

    // SqlQuery<T> sütunları özellik adlarıyla eşler; bu yüzden konumsal record yerine init özellikler.
    private sealed record IndexUsageRow
    {
        public string IndexName { get; init; } = null!;

        public long Seeks { get; init; }

        public long Scans { get; init; }

        public long Lookups { get; init; }
    }
}
