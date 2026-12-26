# T-SQL view ve stored procedure: doluluk raporu

## Sorun

Firma yöneticisi şunu görmek istiyor: seçtiği tarih aralığında her güzergâhta kaç sefer yapıldı, kaç koltuk vardı,
kaçı satıldı, doluluk oranı ve gelir ne. Bu bir **toplama (aggregation)** işi: 30 günde 900 sefer ve 38 640 sefer
koltuğu satırı okunup 20 satıra indirgeniyor.

Uygulamanın geri kalanı EF Core ve LINQ ile yazıldı. Rapor için neden T-SQL?

## Seçenekler

| Seçenek | Artısı | Eksisi |
|---|---|---|
| Satırları çekip C#'ta toplamak | En kolay yazılır | 38 640 satır ağdan geçer; veri büyüdükçe doğrusal yavaşlar |
| LINQ `GroupBy` (EF SQL'e çevirir) | Tip güvenli, tek dil | Koşullu toplamlar ve çok tablolu gruplama karmaşıklaştıkça üretilen SQL'i denetlemek zorlaşır; rapor mantığı yalnızca bu uygulamadan erişilebilir |
| View + stored procedure | Toplama veritabanında, verinin yanında yapılır; aynı rapor SSMS'ten, Power BI'dan, başka bir servisten de çağrılabilir; DBA planı ve indeksleri uygulamayı yeniden yayımlamadan ayarlayabilir | SQL ayrı bir dilde ve derleyici denetimi dışında; sürümlemesi elle yapılır |

Üçüncüsü seçildi. Kural şu: **işlem (OLTP) sorguları LINQ, raporlar T-SQL**. Arama, rezervasyon, yönetim ekranları
LINQ'te kalır çünkü süzgeçleri dinamiktir ve tip güvenliği işe yarar. Rapor sabit biçimli, okuma ağırlıklı ve
uygulama dışından da tüketilebilecek bir sorgudur.

Tuzak: procedure'e iş kuralı koymamak. Burada procedure yalnızca **okur ve toplar**; "kim hangi firmayı görebilir"
kararı C#'ta (`RouteOccupancyReportService`) verilir ve procedure'e parametre olarak iner.

## Nesneler

Tanımlar: `src/TripWise.Infrastructure/Persistence/Migrations/20261226095800_AddRouteOccupancyReport.cs`

### `vw_TripOccupancy` (view)

Sefer başına bir satır: toplam koltuk, satılan koltuk, gelir.

```sql
CREATE OR ALTER VIEW dbo.vw_TripOccupancy
AS
SELECT
    t.Id AS TripId, t.CompanyId, t.RouteId, t.DepartureAt, t.Status,
    COUNT(ts.Id) AS TotalSeats,
    COUNT(CASE WHEN ts.Status = N'Sold' THEN 1 END) AS SoldSeats,
    COALESCE(SUM(CASE WHEN ts.Status = N'Sold' THEN ts.Price END), 0) AS Revenue
FROM dbo.Trips AS t
LEFT JOIN dbo.TripSeats AS ts ON ts.TripId = t.Id
GROUP BY t.Id, t.CompanyId, t.RouteId, t.DepartureAt, t.Status;
```

- View, **saklanmış bir sorgudur**; veri tutmaz. Her kullanımda sorgu yerine açılır (inline edilir) ve dıştaki
  `WHERE` koşulları içeri itilir: procedure tarih aralığı verdiğinde yalnızca o aralığın seferleri taranır.
- Neden sefer düzeyinde? Procedure tarih süzgeci uyguluyor; güzergâh düzeyinde toplanmış bir view'da tarih kalmazdı.
  Aynı view başka raporlara da (gün bazında doluluk, firma bazında gelir) taban olur.
- `COUNT(CASE WHEN ... THEN 1 END)`: koşullu sayım. `CASE` koşul tutmazsa `NULL` döner, `COUNT` `NULL`'ları saymaz.
- `LEFT JOIN`: koltuğu olmayan sefer de (0 koltukla) listelenir; `INNER JOIN` onu sessizce düşürürdü.
- Durum sütunu metin (`N'Sold'`): EF enum'ları ad olarak saklıyor (bkz. not 02). View bu kararın tüketicisi; enum
  adı değişirse view da değişmeli. Bunu test yakalar (aşağıda).

### `usp_GetRouteOccupancyReport` (stored procedure)

```sql
CREATE OR ALTER PROCEDURE dbo.usp_GetRouteOccupancyReport
    @From datetime2, @To datetime2, @CompanyId uniqueidentifier = NULL
AS
BEGIN
    SET NOCOUNT ON;

    SELECT r.Id AS RouteId, r.Code AS RouteCode, r.Name AS RouteName,
           o.City AS OriginCity, d.City AS DestinationCity,
           c.Id AS CompanyId, c.Name AS CompanyName,
           COUNT(*) AS TripCount,
           SUM(v.TotalSeats) AS TotalSeats,
           SUM(v.SoldSeats)  AS SoldSeats,
           CAST(CASE WHEN SUM(v.TotalSeats) = 0 THEN 0
                     ELSE 1.0 * SUM(v.SoldSeats) / SUM(v.TotalSeats) END AS decimal(5, 4)) AS OccupancyRate,
           CAST(SUM(v.Revenue) AS decimal(18, 2)) AS Revenue
    FROM dbo.vw_TripOccupancy AS v
    INNER JOIN dbo.Routes    AS r ON r.Id = v.RouteId
    INNER JOIN dbo.Companies AS c ON c.Id = v.CompanyId
    INNER JOIN dbo.Stations  AS o ON o.Id = r.OriginStationId
    INNER JOIN dbo.Stations  AS d ON d.Id = r.DestinationStationId
    WHERE v.DepartureAt >= @From AND v.DepartureAt < @To
      AND v.Status <> N'Cancelled'
      AND (@CompanyId IS NULL OR v.CompanyId = @CompanyId)
    GROUP BY r.Id, r.Code, r.Name, o.City, d.City, c.Id, c.Name
    ORDER BY c.Name, r.Code
    OPTION (RECOMPILE);
END
```

Mülakatta sorulabilecek ayrıntılar:

- **`SET NOCOUNT ON`**: "n rows affected" mesajlarını kapatır; istemciye gereksiz paket gitmez.
- **`1.0 * ...`**: iki tamsayının bölümü T-SQL'de tamsayıdır (`3 / 4 = 0`). `1.0` ile çarpmak ondalığa çevirir.
- **Sıfıra bölme**: koltuğu olmayan güzergâh için `CASE` ile korunur.
- **Yarı açık aralık `[From, To)`**: "27 Aralık dahil" demek `< 28 Aralık 00:00` demektir. `BETWEEN` iki ucu da
  dahil eder ve gün sınırında çift sayıma ya da kayba yol açar. Günler Türkiye saatiyle verilir; UTC'ye çeviri
  C#'ta yapılır (`TurkeyTime.DayRangeUtc`), procedure UTC alır. Saat dilimi kuralı tek yerde durur.
- **`(@CompanyId IS NULL OR ...)` ve `OPTION (RECOMPILE)`**: "isteğe bağlı süzgeç" kalıbı. SQL Server procedure
  planını ilk çağrıdaki parametrelere göre derleyip önbelleğe alır (**parameter sniffing**). İlk çağrı tüm firmalar
  içinse plan tarama yapar ve tek firmalı çağrılar da o planı kullanır (ya da tersi). `RECOMPILE` her çağrıda planı
  o anki değerlere göre kurar. Bedeli derleme süresidir; rapor seyrek çağrıldığı için kabul edilebilir. Saniyede
  yüzlerce kez çağrılan bir sorguda bunun yerine iki ayrı sorgu ya da dinamik SQL (`sp_executesql`) düşünülür.
- **İptal edilen seferler** rapora girmez; tutulan (Held) koltuk satış sayılmaz.

## EF Core'dan nasıl çağrılıyor

Katmanlar:

```
ReportsController                         (Api)            [Authorize(Policy = CompanyStaff)]
  └─ IRouteOccupancyReportService         (Application)    firma kapsamı, gün → UTC aralığı
       └─ IRouteOccupancyReportReader     (Application)    arayüz
            └─ RouteOccupancyReportReader (Infrastructure) EXEC + SqlParameter
```

Okuyucu Infrastructure'dadır çünkü `EXEC` ve `SqlParameter` SQL Server'a özgüdür; Application katmanı sağlayıcıyı
tanımaz (mimari testi bunu denetler).

```csharp
var from = new SqlParameter("@From", SqlDbType.DateTime2) { Value = fromUtc };
var to = new SqlParameter("@To", SqlDbType.DateTime2) { Value = toUtc };
var company = new SqlParameter("@CompanyId", SqlDbType.UniqueIdentifier) { Value = (object?)companyId ?? DBNull.Value };

return await db.Database
    .SqlQueryRaw<RouteOccupancyRow>(
        "EXEC dbo.usp_GetRouteOccupancyReport @From = @From, @To = @To, @CompanyId = @CompanyId",
        from, to, company)
    .ToListAsync(cancellationToken);
```

- **`SqlQueryRaw<T>` / `SqlQuery<T>`** (EF Core 8+): sonuç kümesini `DbContext`'te tablosu olmayan bir tipe eşler.
  Eşleme sütun adı = özellik adı ile yapılır; `RouteOccupancyRow`'un özellikleri procedure'ün `AS` adlarıyla aynıdır.
  Öncesinde bunun için modele "keyless entity" eklemek gerekiyordu.
- **Parametreler asla metne gömülmez.** Değerler `SqlParameter` olarak gider; SQL injection'a kapalıdır.
  `SqlQuery($"... {deger}")` biçimindeki interpolasyon da güvenlidir (EF `{deger}`'i parametreye çevirir), ama
  `SqlQueryRaw("..." + deger)` biçiminde **birleştirme** güvenli değildir.
- **`EXEC` üzerine LINQ eklenemez.** `SELECT` ile başlayan ham SQL'i EF alt sorguya sarıp `Where`/`OrderBy`
  ekleyebilir; `EXEC` sarılamaz. Bu yüzden süzme ve sıralama procedure'ün içindedir, C# yalnızca `ToListAsync` der.
- **`null` parametrenin türü** açıkça verilir (`SqlDbType.UniqueIdentifier`); sürücü `DBNull`'ın türünü bilemez.

## Migration ile sürümleme

View ve procedure EF modelinin parçası değildir; `dotnet ef migrations add` onları üretmez. Yine de şemanın
parçasıdırlar ve tablolarla **aynı mekanizmayla** sürümlenmeleri gerekir, yoksa "kodun beklediği procedure
veritabanında yok" hatası ancak çalışırken görülür.

1. Boş bir migration üretilir: `dotnet ef migrations add AddRouteOccupancyReport ...`
2. `Up` içine ham SQL yazılır: `migrationBuilder.Sql("CREATE OR ALTER VIEW ...")`. Her `Sql(...)` çağrısı ayrı bir
   batch'tir; `CREATE VIEW` ve `CREATE PROCEDURE` kendi batch'lerinin ilk ifadesi olmak zorundadır.
3. `Down` geri alır, bağımlılık sırasının tersiyle: önce procedure, sonra kullandığı view
   (`DROP PROCEDURE IF EXISTS`, `DROP VIEW IF EXISTS`).
4. API açılışında `MigrateAsync` diğer migration'larla birlikte uygular; `__EFMigrationsHistory` hangi sürümün
   kurulu olduğunu bilir.

**Sonradan değişiklik:** uygulanmış bir migration düzenlenmez (başka ortamlarda çoktan çalışmıştır). Yeni bir
migration eklenir; `Up` yeni tanımı `CREATE OR ALTER` ile yazar, `Down` **bir önceki tanımı** yazar. Tanımlar
büyüdükçe SQL metnini migration'a gömmek yerine gömülü kaynak dosyasından (`.sql`) okumak okunabilirliği artırır;
iki nesne için gerek görülmedi.

Bilinen sınır: view/procedure bir sütuna adıyla bağlıdır ve EF bunu bilmez. `TripSeats.Price` yeniden adlandırılırsa
EF migration'ı tabloyu değiştirir, view bozulur. Koruma testtir (aşağıda); istenirse view `WITH SCHEMABINDING` ile
oluşturulup SQL Server'ın böyle bir değişikliği reddetmesi sağlanabilir.

## Kanıt

| Test | Ne gösteriyor |
|---|---|
| `RouteOccupancyReportTests.Stored_procedure_result_matches_the_same_report_computed_with_linq` | Aynı veri EF ile ham satır olarak çekilip bellekte LINQ ile gruplanır; 20 satır, tüm alanlar (oran ve gelir dahil) procedure çıktısıyla birebir aynı. Test önce veriyi anlamlı kılar: farklı seferlerde farklı sayıda koltuk satılmış, bazı koltuklar tutulmuş, bir sefer iptal |
| `...Totals_match_raw_table_counts_and_cancelled_trips_are_excluded` | Toplamlar tablo sayımlarıyla aynı; iptal edilen seferin satılmış koltukları sayılmıyor |
| `...Date_range_is_inclusive_and_uses_turkey_calendar_days` | Tek günlük aralık o günün seferlerini verir |
| `...Company_admin_sees_only_their_own_company`, `...Company_admin_cannot_request_another_company` | CompanyAdmin yalnızca kendi firmasını görür; başka firma istenirse 403 |
| `CompanyScopeTests` (birim) | Kapsam kararı veritabanına gitmeden verilir; reddedilen istek procedure'ü hiç çağırmaz |
| `CatalogMigrationTests.Catalog_migrations_apply_roll_back_and_reapply` | Migration boş veritabanına uygulanır, `Down` nesneleri kaldırır, yeniden uygulanabilir |

## Kısa cevaplar

- **View ile procedure farkı?** View bir tablo gibi `SELECT` edilir ve başka sorgularla birleştirilebilir; parametre
  almaz. Procedure parametre alır, birden çok ifade çalıştırabilir, ama sonucu başka bir sorguya doğrudan
  katılamaz. Burada view yeniden kullanılabilir taban, procedure parametreli rapor.
- **Indexed view ne zaman?** View'ın sonucu diske yazılır ve her `INSERT/UPDATE`'te güncellenir. Okuma çok, yazma
  azsa kazandırır. Koltuk durumu sık değiştiği (tutma, satış) için burada her satışın maliyetini artırırdı.
- **Procedure'ü nasıl test edersin?** Gerçek SQL Server'da (Testcontainers), bağımsız bir hesapla karşılaştırarak.
  Bellekte çalışan sahte bir veritabanı T-SQL'i çalıştıramaz.
