using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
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
/// <c>SET STATISTICS IO ON</c> ile çalıştırılır; tablo başına mantıksal okuma (logical reads) karşılaştırılır.
/// Sonuç test çıktısına ve <c>search-index-measurement.txt</c> dosyasına yazılır; mülakat notundaki tablo buradan
/// alınmıştır. Test aynı zamanda bir güvencedir: indeksler işe yaramaz hâle gelirse kırılır.
/// </summary>
[Collection(IntegrationTestGroup.Name)]
public sealed partial class SearchIndexMeasurementTests(TripWiseApiFactory factory, ITestOutputHelper output)
{
    /// <summary>İndeks migration'ından bir önceki migration: "önce" durumu.</summary>
    private const string MigrationBeforeIndexes = "AddRouteOccupancyReport";
    private const int Days = 30;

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
        Assert.True(after.Reads("TripSeats") < before.Reads("TripSeats"), report);
        Assert.True(after.Reads("Trips") <= before.Reads("Trips"), report);
        Assert.True(after.TotalReads < before.TotalReads, report);
    }

    private static async Task<Measurement> MeasureAsync(FreshDatabase fresh)
    {
        await using var scope = fresh.NewScope();
        var db = scope.ServiceProvider.GetRequiredService<TripWiseDbContext>();
        var search = scope.ServiceProvider.GetRequiredService<ITripSearchService>();
        var query = new TripSearchQuery { Origin = "İzmir", Destination = "Ankara", Date = TurkeyTime.Today(fresh.Clock).AddDays(10) };

        // Bağlantı elle açılırsa EF onu kapsam boyunca açık tutar; SET STATISTICS IO oturuma (bağlantıya) özgüdür.
        await db.Database.OpenConnectionAsync(Ct);
        var connection = (SqlConnection)db.Database.GetDbConnection();

        await db.Database.ExecuteSqlRawAsync("UPDATE STATISTICS dbo.Trips; UPDATE STATISTICS dbo.TripSeats;", Ct);
        await search.SearchAsync(query, Ct); // ısınma: plan derlenir, sayfalar belleğe alınır

        var reads = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        var rawMessages = new List<string>();

        // SQL Server istatistikleri sonuç kümesi olarak değil "bilgi mesajı" olarak yollar:
        // Table 'Trips'. Scan count 1, logical reads 12, physical reads 0, ...
        void OnInfoMessage(object sender, SqlInfoMessageEventArgs e)
        {
            rawMessages.Add(e.Message);

            foreach (Match match in StatisticsIoLine().Matches(e.Message))
            {
                var table = match.Groups["table"].Value;
                reads[table] = reads.GetValueOrDefault(table) + long.Parse(match.Groups["reads"].Value, CultureInfo.InvariantCulture);
            }
        }

        var usageBefore = await IndexUsageAsync(db);
        await db.Database.ExecuteSqlRawAsync("SET STATISTICS IO ON;", Ct);
        connection.InfoMessage += OnInfoMessage;

        var page = await search.SearchAsync(query, Ct);

        connection.InfoMessage -= OnInfoMessage;
        await db.Database.ExecuteSqlRawAsync("SET STATISTICS IO OFF;", Ct);
        var usageAfter = await IndexUsageAsync(db);

        var usedIndexes = usageAfter
            .Select(u => (u.Key, Seeks: u.Value.Seeks - usageBefore.GetValueOrDefault(u.Key).Seeks, Scans: u.Value.Scans - usageBefore.GetValueOrDefault(u.Key).Scans, Lookups: u.Value.Lookups - usageBefore.GetValueOrDefault(u.Key).Lookups))
            .Where(u => u.Seeks + u.Scans + u.Lookups > 0)
            .OrderBy(u => u.Key, StringComparer.Ordinal)
            .Select(u => $"{u.Key}: seek {u.Seeks}, scan {u.Scans}, lookup {u.Lookups}")
            .ToList();

        Assert.True(reads.Count > 0, $"STATISTICS IO mesajı yakalanamadı. Gelen mesajlar ({rawMessages.Count}): {string.Join(" | ", rawMessages)}");

        return new Measurement(page.Items.Count, reads, usedIndexes);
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
        text.AppendLine("Tablo | mantıksal okuma (önce) | mantıksal okuma (sonra)");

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

    // [GeneratedRegex]: düzenli ifade derleme zamanında koda çevrilir (çalışma zamanında yorumlanmaz).
    [GeneratedRegex(@"Table '(?<table>[^']+)'\. Scan count \d+, logical reads (?<reads>\d+)")]
    private static partial Regex StatisticsIoLine();

    private sealed record Measurement(int TripCount, Dictionary<string, long> ReadsByTable, List<string> UsedIndexes)
    {
        public long TotalReads => ReadsByTable.Values.Sum();

        public long Reads(string table) => ReadsByTable.GetValueOrDefault(table);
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
