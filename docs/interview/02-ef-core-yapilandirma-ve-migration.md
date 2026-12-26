# EF Core yapılandırma ve migration yaklaşımı

## Sorun

Şemanın tamamı (21 alan tablosu, çoka-çok ara tablo, Identity tabloları) ilk günden eksiksiz olmalıydı, çünkü
sonraki oturumlar paralel dallarda çalışacak ve migration eklemeyecekti. Ayrıca şema şu zor kısımları taşımalıydı:
eşzamanlı koltuk satışı, idempotent ödeme, süresi dolan rezervasyonlar, vektör araması.

## Kararlar

### 1. Yapılandırma varlıkta değil, ayrı sınıflarda (`IEntityTypeConfiguration<T>`)

Üç seçenek vardı: varlık üzerinde öznitelikler (`[MaxLength]`, `[Index]`), `OnModelCreating` içinde tek uzun metot,
ya da varlık başına bir yapılandırma sınıfı. Üçüncüsü seçildi:

- Domain projesi EF Core'a başvurmadığı için öznitelikleri kullanamaz (bazıları EF paketinde).
- Varlık başına bir dosya, paralel çalışmada çakışmayı önler. `DbContext`, `ApplyConfigurationsFromAssembly` ile
  hepsini kendisi bulur; yeni yapılandırma eklemek için `DbContext`'e dokunulmaz.

Tür bazındaki kurallar tek yerde, `ConfigureConventions` içinde:

| Kural | Neden |
|---|---|
| `decimal` → `decimal(10,2)` | Para. Unutulursa EF `decimal(18,2)` seçer ve uyarı verir |
| `DateTime` → okurken `Kind = Utc` | `datetime2` saat dilimi taşımaz; okunan değer "belirsiz" gelir ve JSON'a `Z` eksiz yazılır, istemci yerel saat sanar |
| enum → `nvarchar(20)` | Veritabanı okunaklı; enum'a araya değer eklemek güvenli |

### 2. Zengin alan modeli EF ile nasıl eşleniyor

Varlıkların `private set` özellikleri, parametresiz `private` kurucuları ve salt okunur koleksiyonları var
(`IReadOnlyCollection<Seat> Seats => _seats`). EF Core bunlarla çalışabiliyor: özel kurucuyu ve özel ayarlayıcıları
kullanır, koleksiyonu adlandırma kuralıyla bulduğu `_seats` alanına doldurur. Yani kapsülleme için kalıcılıktan ödün
verilmedi.

### 3. Silme davranışı her ilişkide açıkça yazıldı

SQL Server, bir tabloya birden fazla yoldan ulaşan basamaklı silmeyi (multiple cascade paths) reddeder. Varsayılana
bırakmak yerine her ilişkide karar verildi: bir bütünün parçaları `Cascade` (otobüs → koltuk, sefer → sefer koltuğu,
rezervasyon → kalem, belge → parça), bağımsız kayıtlar arası `Restrict` (firma → otobüs, koltuk → sefer koltuğu,
kullanıcı → rezervasyon). `Restrict`, yanlışlıkla toplu silmeye karşı da koruma.

### 4. İndeksler ve kısıtlar sorgulara göre

| Kısıt / indeks | Hangi ihtiyaç |
|---|---|
| `TripSeats (TripId, SeatId)` benzersiz | Bir koltuk bir seferde bir kez bulunur |
| `Trips (BusId, DepartureAt)` benzersiz | Aynı otobüs aynı anda iki sefere çıkamaz; seed'in kopya üretmemesinin de dayanağı |
| `Trips (RouteId, DepartureAt)`, `(CompanyId, DepartureAt)` | Sefer arama ve firma ekranları |
| `IdempotencyRecords (UserId, Key)` benzersiz | Idempotency'nin kendisi: yarışan iki istekten biri kısıt ihlali alır |
| `Reservations (Status, ExpiresAt)` | Süresi dolanları tarayan iş |
| `TripSeats (HeldUntil)` filtreli: `Status = 'Held'` | Yalnızca tutulan koltukları içeren küçük indeks |
| `OutboxMessages (OccurredAt)` filtreli: `ProcessedAt IS NULL` | İşlenmemiş mesajlar; işlenenler indekste yer tutmaz |
| `ReservationItems (TicketNumber)` benzersiz, filtreli: `IS NOT NULL` | Bilet numarası onaydan önce boş |
| `Stations.City`, `Name`: `Latin1_General_100_CI_AI` collation | "izmir" = "Izmir" = "İzmir"; Türkçe karakteri atlayan kullanıcı ve dil modeli için |

### 5. `RowVersion`: iyimser eşzamanlılık

`TripSeat` ve `Reservation` üzerinde `rowversion` sütunu var (`IsRowVersion()`). SQL Server bu sütunu her `UPDATE`'te
kendisi değiştirir. EF güncellerken `WHERE Id = @id AND RowVersion = @okunan` yazar; satır arada değiştiyse 0 satır
etkilenir ve `DbUpdateConcurrencyException` fırlar. Kilit tutulmaz; çakışma nadirse bu, kötümser kilitten ucuzdur.
API bu exception'ı 409'a çevirir.

### 6. Vektör sütunu

`KnowledgeChunks.Embedding` SQL Server 2025'in yerel `vector(1024)` türünde. EF Core 10 bu türü
`SqlVector<float>` CLR türüyle eşler. Domain'in SqlClient'a bağımlı olmaması için varlıkta alan
`ReadOnlyMemory<float>`; aradaki dönüşümü `EmbeddingVectorConverter` yapar.

Bunun bir sonucu var: EF'in `EF.Functions.VectorDistance(...)` metodu `SqlVector<float>` türünde özellik bekler,
dönüştürücülü özellikle LINQ içinde kullanılamaz. Arama, Infrastructure'da ham SQL ile yazılır
(`VECTOR_DISTANCE('cosine', Embedding, @query)`, parametre `SqlVector<float>`); çalışan örnek
`SchemaBehaviorTests` içindedir. Derlem küçük olduğu için tam (exact) arama yeterli; vektör indeksi yok.

### 7. Tek migration, açılışta uygulanır

- Tek `InitialCreate` migration'ı tüm şemayı kurar. Paralel dallar migration üretmez: iki dalın ayrı ayrı ürettiği
  migration'lar model anlık görüntüsü (`ModelSnapshot`) dosyasında çakışır.
- API açılışta `Database.MigrateAsync()` çağırır. Yerel geliştirme için doğru seçim; gerçek üretimde birden çok
  örnek aynı anda açılacağı için migration ayrı bir dağıtım adımında (ör. `dotnet ef migrations bundle`) çalıştırılır.
  `Database:MigrateOnStartup` ayarı bu yüzden var.
- Migration üretmek için uygulama çalıştırılmaz; `DesignTimeDbContextFactory` yeterlidir ve veritabanına bağlanmaz.

### 8. Seed kod ile, yeniden çalıştırılabilir

`HasData` (migration'a gömülü seed) yerine açılışta çalışan `DatabaseSeeder` seçildi, çünkü veri tarihe bağlı
("bugünden itibaren 30 gün") ve parola özetlemesi gerekiyor. Kopya üretmemesi iki şeye dayanır:

- Her kayıt doğal anahtarıyla aranır (firma → slug, otobüs → plaka, güzergâh → firma+kod, sefer → otobüs+kalkış);
  yalnızca eksikler eklenir. Ertesi gün açılınca yalnızca yeni günün seferleri eklenir.
- Fiyat oynaması rastgele değil: (sefer, tarih) anahtarının SHA-256 özetinden türetilir. Aynı gün aynı sefer her
  makinede aynı fiyatı alır.

Kullanıcı parolaları ortam değişkeninden gelir; parolası verilmeyen kullanıcı oluşturulmaz.

## Kodda nerede

| Ne | Dosya |
|---|---|
| DbContext ve tür kuralları | `src/TripWise.Infrastructure/Persistence/TripWiseDbContext.cs` |
| Varlık yapılandırmaları | `src/TripWise.Infrastructure/Persistence/Configurations/` |
| Dönüştürücüler (UTC, vektör) | `src/TripWise.Infrastructure/Persistence/Converters/` |
| Migration | `src/TripWise.Infrastructure/Persistence/Migrations/` |
| Açılışta migration + seed | `src/TripWise.Infrastructure/Persistence/DatabaseInitializer.cs` |
| Seed | `src/TripWise.Infrastructure/Persistence/Seed/` |

## Hangi test kanıtlıyor

`tests/TripWise.IntegrationTests/Persistence/` (gerçek SQL Server 2025 konteyneri):

- `MigrationAndSeedTests.Migrations_apply_to_an_empty_database_and_match_the_model`: migration boş veritabanına
  uygulanır; `HasPendingModelChanges()` yanlıştır (biri varlığı değiştirip migration'ı unutursa kırılır);
  `Embedding` sütunu gerçekten `vector`, `RowVersion` sütunları gerçekten `rowversion`.
- `Seed_creates_the_sample_universe_and_is_idempotent`: tablo sayıları beklenen değerlerde; ikinci çalıştırma
  hiçbir sayıyı değiştirmez.
- `Seed_on_the_next_day_adds_only_the_new_day`: saat bir gün ileri alınınca yalnızca bir günlük sefer eklenir.
- `SchemaBehaviorTests.Concurrent_updates_of_the_same_trip_seat_fail_with_concurrency_exception`: iki `DbContext`
  aynı koltuğu okur, ikisi de tutmaya çalışır; ikincisi `DbUpdateConcurrencyException` alır.
- `SchemaBehaviorTests.Vector_column_round_trips_and_supports_vector_distance_search`: vektör yazılır, okunur ve
  `VECTOR_DISTANCE` ile en yakın parça doğru sırada döner.

## Mülakatta sorulabilecekler

- **"`rowversion` yerine neden `SELECT ... WITH (UPDLOCK)` değil?"** Kötümser kilit, satırı transaction boyunca tutar
  ve bekleyenleri sıraya sokar; yoğun satışta kilit zincirleri ve zaman aşımı üretir. İyimser yaklaşımda kaybeden
  hemen 409 alır ve yeniden dener. Koltuk için ilk savunma zaten Redis'teki kısa süreli tutma; `rowversion` son
  savunma hattı.
- **"Guid birincil anahtar SQL Server'da parçalanma yaratmaz mı?"** Yaratır. Kimlikler UUID v7 (zamana göre sıralı)
  ama SQL Server `uniqueidentifier`'ı farklı bayt sırasıyla karşılaştırdığı için kümelenmiş indekste tam sıralı
  olmaz. Bu ölçekte önemsiz; büyürse seçenekler: `NEWSEQUENTIALID()`, ayrı bir `bigint` kümelenmiş anahtar.
- **"Enum'u neden metin sakladınız?"** Okunaklılık ve güvenli evrim için; bedeli birkaç bayt ve metin karşılaştırması.
  Filtreli indekslerde değer metin olarak geçtiği için (`[Status] = N'Held'`) enum adını değiştirmek migration ister.
