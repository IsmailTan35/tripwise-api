# EF Core sorgu performansı: sefer araması

## Sorun

`GET /api/trips/search` projenin en çok çağrılan ucu ve asistanın `search_trips` aracı da aynı servisi kullanıyor.
Her sefer için dönen bilgi altı tablodan geliyor: sefer, güzergâh, iki durak, firma, otobüs, sefer koltukları
(boş / cam kenarı / tekli sayıları) ve otobüsün olanakları.

EF Core ile bunu yazmanın en kısa yolu en yavaş olanıdır:

```csharp
// YAPMA: N+1
var trips = await db.Trips.Where(...).ToListAsync();          // 1 sorgu
foreach (var trip in trips)
{
    var free = await db.TripSeats.CountAsync(s => s.TripId == trip.Id && ...);   // her sefer için +1
}
```

20 seferlik sayfa 21 sorgu, 100 seferlik sayfa 101 sorgu demektir. Buna **N+1** denir: 1 liste sorgusu + satır
başına 1 sorgu. Geliştirme verisinde fark edilmez, üretimde her sorgunun ağ gidiş-dönüşü toplanır.

## N+1 nasıl oluşur, nasıl yakalanır

Üç yaygın kaynağı:

1. **Döngü içinde sorgu** (yukarıdaki örnek).
2. **Lazy loading**: `trip.Bus.Company.Name` yazınca EF arka planda sorgu atar. Bu projede lazy loading kapalıdır
   (proxy paketi yok); gezinti özelliği yüklenmediyse `null` gelir, sessizce sorgu atılmaz.
3. **Projeksiyon içinde çevrilemeyen ifade**: `Select` içinde C# metodu çağırmak sorgunun bir kısmını belleğe taşır.

Yakalama yolları:

- **Komut sayan interceptor ile test** (bu projede kullanılan; aşağıda).
- Geliştirmede SQL logu: `Microsoft.EntityFrameworkCore.Database.Command` kategorisini `Information` yapmak.
  Aynı sorgunun farklı parametreyle art arda tekrarı N+1 imzasıdır.
- Üretimde OpenTelemetry izleri: tek HTTP isteğinin altında onlarca SQL span'i.

Gözle yakalamak kalıcı değildir; biri altı ay sonra projeksiyona bir alan ekler ve N+1 geri gelir. Bu yüzden test.

## Çözüm: sabit sayıda sorgu

`TripSearchService.SearchAsync` sayfa kaç satır olursa olsun **en fazla 4 SQL komutu** çalıştırır:

| # | Sorgu | Neden ayrı |
|---|---|---|
| 1 | `COUNT(*)` | Toplam kayıt sayısı (sayfalama zarfı için) |
| 2 | Sayfa: `ORDER BY DepartureAt, Id OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY`, sefer + güzergâh + duraklar + firma + otobüs alanları tek projeksiyonda | Asıl veri |
| 3 | Koltuk sayıları: sayfadaki sefer kimlikleri için **tek** `GROUP BY TripId` | Sefer başına ayrı `COUNT` yerine toplu |
| 4 | Olanaklar: sayfadaki otobüs kimlikleri için tek sorgu | Bire-çok ilişki; ana sorguya katılırsa satır çoğalır |

Sonuç boşsa 2-4 çalışmaz (1 komut). Tarih satış penceresinin dışındaysa hiç sorgu atılmaz (0 komut).

Kullanılan teknikler, her biri mülakatta ayrı soru olabilir:

### `AsNoTracking`

EF varsayılan olarak okuduğu her entity'yi **change tracker**'a kaydeder: bir kopyasını saklar ki `SaveChanges`'te
neyin değiştiğini bulabilsin. Salt okunur bir sorguda bu boşa giden bellek ve işlemcidir. `AsNoTracking()` bunu
kapatır. Not: sorgu entity değil DTO döndürüyorsa (projeksiyon) EF zaten izlemez; yine de yazılır çünkü niyeti
açıkça söyler ve biri projeksiyonu kaldırırsa koruma kalır.

### DTO projeksiyonu (`Select`)

```csharp
.Select(t => new TripRow { Id = t.Id, DepartureAt = t.DepartureAt, CompanyName = t.Company.Name, ... })
```

- SQL'de yalnızca seçilen sütunlar yer alır (`SELECT *` değil). Covering index'in işe yaraması buna bağlıdır.
- `t.Company.Name` yazmak `Include` gerektirmez; EF projeksiyondaki gezintiyi `JOIN`'e çevirir.
- TypeScript benzetmesi: Prisma'daki `select: { ... }` ile aynı fikir; `include` ise tüm satırı getirir.

### `Include` zinciri neden yok

`Include(t => t.Seats).Include(t => t.Bus).ThenInclude(b => b.Amenities)` tek SQL üretir ama **kartezyen çarpım**
yapar: 46 koltuk × 4 olanak = sefer başına 184 satır, 20 seferlik sayfada 3 680 satır; her satırda sefer sütunları
tekrar eder. Üstelik bize koltukların kendisi değil **sayısı** lazım. `Include`, entity'yi değiştirip kaydetmek
için yüklerken doğrudur (ör. `AdminTripService.UpdateAsync` fiyat değişince koltukları günceller), okuma ucunda
değil.

### Toplu sayım

```csharp
db.TripSeats.Where(s => tripIds.Contains(s.TripId))
    .GroupBy(s => s.TripId)
    .Select(g => new { TripId = g.Key, Total = g.Count(), Available = g.Count(isAvailable), ... })
```

SQL karşılığı `COUNT(CASE WHEN ... THEN 1 END)`; tek geçişte dört sayı. `tripIds.Contains` EF Core 10'da
parametreli bir listeye çevrilir, sayfa büyüse de komut sayısı değişmez.

"Boş" tanımı tek yerde durur (`TripSeatAvailability`): `Available` ya da süresi dolmuş `Held`. Süresi dolan
tutmayı bir arka plan işi temizlemese bile arama doğru sayar.

### Veritabanında sayfalama

`Skip/Take` SQL'e `OFFSET/FETCH` olarak iner. Tuzaklar:

- `ToList()`'ten **sonra** `Skip/Take` yazmak tüm tabloyu belleğe çeker.
- Sıralama **kararlı** olmalı: `OrderBy(DepartureAt).ThenBy(Id)`. Aynı saatte iki sefer varsa ikinci anahtar
  olmadan SQL Server sıralamayı her çağrıda değiştirebilir; aynı sefer iki sayfada görünür ya da hiç görünmez.
- `pageSize` üst sınırı var (100); istemci 1 000 000 isteyemez.
- Derin sayfalarda `OFFSET` atlanan satırları yine okur. Çok derin sayfalama gerekiyorsa **keyset pagination**
  ("şu kalkış saatinden sonrakiler") kullanılır. Arama en çok 30 günlük pencereyle sınırlı olduğu için gerekmedi.

### Split query ne zaman

`AsSplitQuery()`, `Include` edilen her koleksiyonu ayrı SQL'le yükler; kartezyen çarpımı önler.

- **Kullan**: entity'yi birden çok koleksiyonuyla birlikte gerçekten yüklemen gerekiyorsa (ör. otobüs + koltuklar
  + olanaklar).
- **Bedeli**: birden çok gidiş-dönüş ve sorgular arasında tutarlılık garantisi yok (araya başka bir işlem
  girebilir; gerekiyorsa transaction).
- **Burada**: kullanılmadı. Yapılan şey split query'nin elle yazılmış ve daha dar hâli: koleksiyonlar ayrı
  sorguyla ama yalnızca gereken sütunlar ve toplamlar çekiliyor.

### Sargable süzgeçler

"Sargable" (search-argument-able): koşul indeksle aranabilir biçimde yazılmış demektir.

- **Tarih ve saat aralığı**: "27 Aralık akşamı (Türkiye saati)" C#'ta UTC aralığına çevrilir
  (`[15:00Z, 21:00Z)`) ve `DepartureAt >= @from AND DepartureAt < @to` olarak gider. Sütuna fonksiyon uygulamak
  (`DATEPART(hour, DATEADD(hour, 3, DepartureAt)) >= 18`) aynı sonucu verir ama indeksi kullanamaz; her satır
  hesaplanır.
- **Şehir eşleşmesi**: `Stations.City` sütununun collation'ı `Latin1_General_100_CI_AI` (büyük-küçük harf ve
  aksan duyarsız). "izmir", "İzmir", "Izmir" aynı sonucu verir ve karşılaştırma `LOWER()` gibi bir fonksiyon
  gerektirmez.
- **Satış penceresi**: geçmiş seferler ve 30 günden ilerisi yine `DepartureAt` aralığıyla elenir.

## Kanıt: komut sayan interceptor

`tests/TripWise.IntegrationTests/Trips/SqlCommandCounter.cs` bir `DbCommandInterceptor`'dır; EF'in çalıştırdığı her
komutu sayar. Test, API'yi bu interceptor eklenmiş olarak ayağa kaldırır ve gerçek SQL Server'a (Testcontainers)
karşı çalışır.

| Test (`TripSearchQueryCountTests`) | Beklenen |
|---|---|
| `Search_executes_a_fixed_number_of_sql_commands` | Tam 4 komut |
| `Command_count_does_not_grow_with_page_size` | `pageSize` 1, 2, 5 ve 100 için yine 4 |
| `Search_does_not_select_whole_entities` | Üretilen SQL yalnızca projeksiyondaki sütunları seçer |
| `Empty_result_stops_after_the_count_query` | 1 |
| `Out_of_range_date_does_not_touch_the_database` | 0 |
| `Trip_detail_and_seat_list_use_fixed_command_counts` | Detay 4, koltuk listesi 1 |

Testin değeri "4" sayısında değil, **sayfa büyüdükçe değişmemesinde**. N+1 olan bir uygulamada `pageSize=100`
testi 100'den fazla komut sayar ve kırılır.

## İndeksler ve ölçüm

Arama iki tabloya yük bindirir: `Trips` (güzergâh + kalkış aralığı) ve `TripSeats` (sefer başına sayım).
İlk migration'daki indeksler anahtar sütunları içeriyordu ama sorgunun okuduğu diğer sütunları içermiyordu; bu
durumda SQL Server ya her satır için clustered index'e gider (**key lookup**) ya da indeksi bırakıp tabloyu tarar.

`20261226101944_AddTripSearchCoveringIndexes` iki indeksi **covering** yapar (sorgunun ihtiyacı olan her sütun
indeksin içinde; tabloya hiç gidilmez):

| İndeks | Anahtar | `INCLUDE` |
|---|---|---|
| `IX_Trips_RouteId_DepartureAt` | `RouteId, DepartureAt` | `Status, BasePrice, BusId, CompanyId, ArrivalAt` |
| `IX_TripSeats_TripId_Status` | `TripId, Status` | `SeatId, HeldUntil, Price` |

EF Core'da: `builder.HasIndex(...).IncludeProperties(...)` (SQL Server sağlayıcısına özgü).

Bedeli: indeks büyür ve her `INSERT/UPDATE` onu da günceller. `TripSeats.Status` her tutma ve satışta değiştiği
için bu indeks yazma maliyetini artırır; okuma/yazma oranı (arama, rezervasyondan çok daha sık) bunu haklı çıkarır.

### Nasıl ölçüldü

`SearchIndexMeasurementTests` aynı veriyle (30 günlük seed: 900 sefer, 38 640 sefer koltuğu) aynı aramayı
(İzmir→Ankara, tek gün, 5 sefer dönüyor) iki şemada çalıştırır: indeks migration'ı **geri alınmış** hâlde ve
**uygulanmış** hâlde. Her seferinde:

- Veritabanının plan önbelleği boşaltılır (`ALTER DATABASE SCOPED CONFIGURATION CLEAR PROCEDURE_CACHE`), arama bir
  kez çalıştırılır ve `sys.dm_exec_query_stats`'tan her sorgunun `last_logical_reads` değeri okunur.
  **Logical reads**: sorgunun okuduğu 8 KB'lık sayfa sayısı; `SET STATISTICS IO ON`'un raporladığı ölçünün aynısı.
- `sys.dm_db_index_usage_stats` ile hangi indeksin seek / scan / key lookup aldığı okunur.

Süre değil logical reads ölçülür çünkü süre makineye ve önbelleğe göre oynar; okunan sayfa sayısı aynı veri ve
aynı plan için neredeyse sabittir. İki ayrı koşuda değerler birkaç sayfa oynadı (toplam 2386 → 199 ve
2392 → 198); aşağıdaki tablo ilk koşunundur.

Not: ilk denemede `SET STATISTICS IO ON` + `SqlConnection.InfoMessage` kullanıldı; EF Core üzerinden çalışan
sorgular için hiç mesaj yakalanamadı (nedeni araştırılmadı). Ölçüm bu yüzden DMV'lere taşındı; SSMS'te elle
bakarken `SET STATISTICS IO ON` hâlâ en kısa yoldur.

### Sonuç

Ölçüm tarihi 26 Aralık 2026, SQL Server 2025 (Testcontainers). Kaynak: testin yazdığı
`tests/TripWise.IntegrationTests/bin/Debug/net10.0/search-index-measurement.txt`.

| Sorgu | Logical reads (önce) | Logical reads (sonra) |
|---|---:|---:|
| 1. Sefer sayımı (`COUNT`) | 32 | 23 |
| 2. Sefer sayfası (Trips + JOIN'ler) | 52 | 43 |
| 3. Koltuk sayıları (TripSeats `GROUP BY`) | 2256 | 87 |
| 4. Olanaklar (Buses) | 46 | 46 |
| **Toplam** | **2386** | **199** |

Kullanılan indeksler:

| | Önce | Sonra |
|---|---|---|
| `Trips` | `IX_Trips_RouteId_DepartureAt` seek 2 + `PK_Trips` **key lookup 2** | `IX_Trips_RouteId_DepartureAt` seek 2, lookup yok |
| `TripSeats` | `IX_TripSeats_TripId_SeatId` seek 15 + `PK_TripSeats` **key lookup 3** | `IX_TripSeats_TripId_Status` seek 3, lookup yok |

Okuması:

- Kazancın neredeyse tamamı **koltuk sayımında**: 2256 → 87 sayfa (yaklaşık 26 kat). Eski indeks sayımın ihtiyacı
  olan `HeldUntil` ve `SeatId` sütunlarını içermiyordu; SQL Server her koltuk satırı için clustered index'e gidiyordu
  (key lookup); her lookup birkaç sayfa okur ve bu, sayfadaki beş seferin her koltuğu için tekrarlanır.
- İlginç ayrıntı: önceki şemada optimizer `(TripId, Status)` indeksini **kullanmadı**; `(TripId, SeatId)` indeksini
  seçti. Anahtarı doğru olan ama sütunları eksik bir indeks, seçilmeyen bir indekstir.
- `Trips` tarafında kazanç küçük (52 → 43) çünkü sayfada yalnızca 5 sefer var; key lookup sayısı satır sayısıyla
  büyür, 100 satırlık sayfada fark büyür. Bu ölçülmedi.
- Olanak sorgusu değişmedi; ona indeks eklenmedi. `IX_Buses_PlateNumber` taraması küçük `Buses` tablosunda önemsiz; tablo büyürse yeniden bakılmalı.

Ölçülmeyenler: süre (ms), eşzamanlı yük altındaki davranış, indekslerin `INSERT/UPDATE` maliyetine etkisi ve
30 günden büyük veri.

## Kısa cevaplar

- **N+1 nedir?** Liste için 1 sorgu, her satır için 1 sorgu daha. Projeksiyon ve toplu sorguyla çözülür;
  interceptor sayan testle korunur.
- **`AsNoTracking` ne zaman kullanılmaz?** Entity'yi değiştirip `SaveChanges` çağıracaksan. İzlenmeyen entity'deki
  değişiklik kaydedilmez.
- **`Include` mı `Select` mi?** Yazmak için yüklüyorsan `Include`, okumak için `Select`.
- **`IQueryable` ile `IEnumerable` farkı?** `IQueryable` henüz çalışmamış bir sorgu tarifidir; üzerine eklenen
  `Where/Skip/Take` SQL'e girer. `IEnumerable`'a döndüğü anda (ör. `ToList`, `AsEnumerable`) gerisi bellekte çalışır.
- **Covering index nedir?** Sorgunun okuduğu tüm sütunları (anahtar + `INCLUDE`) içeren indeks; key lookup'ı
  ortadan kaldırır.
