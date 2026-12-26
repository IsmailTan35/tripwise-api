# Koltuk seçimi eşzamanlılığı

## Sorun

Bir koltuk yalnızca bir kişiye satılabilir, ama iki yolcu aynı koltuğa aynı anda tıklayabilir. Naif kod şöyledir:

```
1. koltuğu oku            → "boş"
2. boşsa tut ve kaydet
```

İki istek 1. adımı aynı anda yaparsa ikisi de "boş" görür ve ikisi de 2. adıma geçer. Sonuç: aynı koltuk için iki
rezervasyon (çift satış). Buna **check-then-act yarışı** denir: denetim ile eylem arasında dünya değişir.

Çözmemiz gereken dört şey var:

1. Aynı koltuğa N eşzamanlı istekten **tam biri** kazanmalı.
2. Birden çok koltuk isteyen bir istek ya **hepsini** almalı ya **hiçbirini** (kısmi tutma kalmamalı).
3. Koltuğu tutan kişi ödemeyi bitirmezse koltuk kendiliğinden boşalmalı (10 dakika).
4. Bunlar, yardımcı bir bileşen (Redis) çalışmadığında da doğru kalmalı.

## Çözüm: iki katman

| | 1. katman: Redis kilidi | 2. katman: `TripSeat.RowVersion` |
|---|---|---|
| Ne | `SET anahtar jeton NX PX 15000` | SQL Server `rowversion` sütunu + iyimser eşzamanlılık |
| Görevi | Kaybedeceği belli istekleri veritabanına uğratmadan reddetmek | Çift satışı **engellemek** |
| Doğruluk buna bağlı mı | Hayır | Evet |
| Çalışmazsa | İstek devam eder (fail-open), günlüğe uyarı yazılır | Çalışmaması söz konusu değil: verinin durduğu yer |
| Kod | `Infrastructure/Reservations/RedisSeatHoldLock.cs` | `Application/Features/Reservations/ReservationDraftService.cs` |

Tutmanın kendisi (10 dakika) Redis'te **değil**, veritabanındadır: `TripSeat.Status = Held`, `HeldByUserId`,
`HeldUntil`. Redis'teki kilit yalnızca isteğin kritik bölümü boyunca (milisaniyeler) durur ve istek bitince bırakılır.

### 2. katman nasıl çalışır (asıl koruma)

`rowversion`, SQL Server'ın satır her değiştiğinde kendisinin artırdığı 8 baytlık bir sayaçtır. EF Core'a "bu sütun
eşzamanlılık belirtecidir" denince (`IsRowVersion()`), her `UPDATE` şu biçimde gider:

```sql
UPDATE TripSeats SET Status = 'Held', HeldByUserId = @u, HeldUntil = @t
WHERE Id = @id AND RowVersion = @okudugumSurum;
```

Satır ben okuduktan sonra değiştiyse `WHERE` hiçbir satırla eşleşmez, **0 satır** etkilenir ve EF
`DbUpdateConcurrencyException` fırlatır. Kilit yoktur; "kimse dokunmadıysa yaz" denir. Adı bu yüzden **iyimser**
eşzamanlılıktır: çakışmanın nadir olduğu varsayılır, çakışma olursa yazarken fark edilir.

Kısmi tutmayı engelleyen şey tek `SaveChanges` çağrısıdır: N koltuğun `UPDATE`'i, rezervasyon ve kalemlerin
`INSERT`'i tek transaction'da gider. Koltuklardan biri bile çakışırsa transaction'ın tamamı geri alınır.

### 1. katman ne kazandırır

Yalnızca veritabanı olsaydı da doğru çalışırdı (testi var). Redis'in kattığı şey:

- 20 istek aynı koltuğa geldiğinde, kilidi alamayan istekler koltukları okumadan ve `UPDATE` denemeden döner.
  Veritabanına giden iş azalır. (Bunu **ölçmedim**; gecikme ya da işlem hacmi karşılaştırmam yok. İddia ettiğim şey
  yalnızca akıştır: kilidi alamayan istek SQL çalıştırmaz.)
- Birden çok koltukta kilit hep-ya-hiç alınır (Lua betiği); çakışan iki küme veritabanında karşılaşmaz.

### Redis kilidinin ayrıntıları

- **`NX`**: anahtar yoksa yaz. "Bak, yoksa yaz" tek komutta, atomik.
- **`PX 15000`**: 15 saniye sonra kendiliğinden silinir. Kilidi alan süreç çökerse kilit sonsuza kadar kalmaz.
- **Jeton**: değer olarak rastgele bir jeton yazılır. Bırakırken düz `DEL` kullanılmaz; "değer benim jetonumsa sil"
  denir (Lua betiği). Aksi hâlde şu olur: A'nın kilidinin süresi dolar, B kilidi alır, A işini bitirip `DEL` der ve
  **B'nin** kilidini siler.
- **Çok anahtar**: 3 koltuk için 3 anahtar. Betik önce hepsine bakar, biri bile doluysa hiçbirini yazmaz.
- **Anahtar biçimi**: `tripwise:seat-lock:{<seferId>}:<koltukNo>`. Süslü parantez Redis Cluster'da aynı seferin
  anahtarlarını aynı düğüme düşürür (çok anahtarlı betik için şart). Tek düğümde etkisi yok.

### Redis kilidi neden tek başına yetmez

- Süresi dolabilir: süreç 15 saniyeden uzun duraklarsa (GC, ağ) kilit düşer ve ikinci bir istek içeri girer. Kilidi
  tutan taraf bunu fark etmez.
- Redis çöküp yeniden başlarsa ya da yedek düğüme geçilirse kilit kaybolabilir.
- Redis'e ulaşılamıyorsa iki seçenek kalır: satışı durdurmak ya da kilitsiz devam etmek.

Bu yüzden kilit "öneri"dir, hüküm veritabanınındır. Redis'e ulaşılamazsa istek reddedilmez; koltuk tutma yalnızca
veritabanı korumasıyla sürer.

## Yarış koşulu adım adım

İki yolcu (A ve B) 7 numaralı koltuğu istiyor, Redis **yok** (en kötü durum):

| Adım | A | B | Veritabanı (koltuk 7) |
|---|---|---|---|
| 1 | Koltuğu okur: boş, sürüm `0x…A1` | | `Available`, `A1` |
| 2 | | Koltuğu okur: boş, sürüm `0x…A1` | `Available`, `A1` |
| 3 | `UPDATE … WHERE RowVersion = A1` → 1 satır | | `Held (A)`, sürüm `A2` oldu |
| 4 | Rezervasyonu yazar, commit | | |
| 5 | | `UPDATE … WHERE RowVersion = A1` → **0 satır** | `Held (A)`, `A2` |
| 6 | | `DbUpdateConcurrencyException`; transaction geri alınır | |
| 7 | | Koltuğu yeniden okur: `Held` → **409** `reservation.seats_unavailable` | |

5. adım yarışın çözüldüğü yerdir: B'nin elindeki sürüm eskidir. SQL Server aynı satırı güncelleyen iki `UPDATE`'i
sıraya sokar (satır kilidi), bu yüzden "ikisi de 1 satır etkiledi" durumu oluşamaz.

Redis **varken** aynı senaryo: A kilidi alır; B'nin `SET NX`'i başarısız olur ve B veritabanına hiç gitmeden
**409** `reservation.seats_busy` alır.

Çakışmadan sonra servis koltuğu yeniden okur ve en çok 3 kez dener. Neden: çakışmanın sebebi her zaman rakip bir
satış değildir. Yönetici aynı anda sefer fiyatını değiştirirse de koltuk satırı değişir; koltuk hâlâ boştur ve
yeniden denemek doğrudur.

## Süre dolumu

`TripSeat.IsAvailableAt(now)`: koltuk `Available` ise **ya da** `Held` ama `HeldUntil <= now` ise alınabilir.
Yani süresi geçmiş tutma, satırda hâlâ "Held" yazsa bile boş sayılır. Aynı kural okuma tarafında da geçerlidir
(koltuk haritası, sefer aramasındaki boş koltuk sayıları, rezervasyonun `Expired` görünmesi).

Sonuç: **doğruluk arka plan işine bağlı değildir.** İş hiç çalışmasa da süresi dolan koltuk satılabilir; iş yalnızca
kayıtları toparlar (`IReservationExpirationService.ExpireDueAsync`). İş koltuğu bırakırken "hâlâ bu rezervasyonun
süresi dolmuş tutması mı?" diye bakar; arada başkası koltuğu yeniden tutmuşsa dokunmaz.

## Denenen ve elenen seçenekler

**Kötümser kilit (`SELECT … WITH (UPDLOCK, ROWLOCK)`).** Koltuk okunurken kilitlenir, ikinci istek bekler. Doğru
çalışır. Elenme nedeni: bekleyen her istek bir veritabanı bağlantısını ve bir transaction'ı açık tutar; popüler bir
seferde bağlantı havuzu bekleyenlerle dolar. Üstelik bekleyenlerin neredeyse hepsi sonunda "koltuk alınmış" yanıtı
alacaktır; beklemenin kazancı yok. İyimser yaklaşımda kaybeden hemen öğrenir.

**`SERIALIZABLE` yalıtım düzeyi.** "Oku, sonra yaz" dizisini veritabanına emanet eder. İki işlem de koltuğu okuyup
paylaşımlı kilit alır, ikisi de yazmak ister, biri deadlock kurbanı seçilir (hata 1205). Yani doğruluk deadlock
üzerinden sağlanır, aralık kilitleri ilgisiz satırları da kilitler ve hata "koltuk alınmış" değil "deadlock" olarak
gelir. `RowVersion` aynı sonucu kilit tutmadan ve anlamlı bir hatayla verir.

**Benzersiz indeks (ör. `(TripSeatId)` üzerinde "etkin tutma" tablosu).** Çift satışı indeksle engellemek sağlamdır
ve idempotent ödemede tam olarak bunu kullandım. Koltukta kullanmadım, çünkü koltuğun durumu zaten tek satırdadır
(`TripSeat`); ayrı bir tablo aynı bilgiyi iki yerde tutmak olurdu.

**Yalnızca Redis (tutmanın kendisi de Redis'te, 10 dakika TTL ile).** Basit görünür, ama o zaman "koltuk kimde"
sorusunun cevabı iki depoya bölünür (tutma Redis'te, satış SQL'de) ve Redis'in veri kaybı çift satışa dönüşür.
Koltuk haritası sorgusu da her koltuk için Redis'e bakmak zorunda kalır.

**Kuyruk (her seferin isteklerini sıraya dizmek).** Yarışı tümüyle kaldırır, ama tek süreç varsayar ya da dağıtık
bir kuyruk gerektirir; bu projenin ölçeğinde gereksiz karmaşıklık.

## HTTP yanıtları

| Durum | Kod | Neden bu kod |
|---|---|---|
| Koltuk satılmış ya da tutuluyor | 409 `reservation.seats_unavailable` | İstek doğru; kaynağın şu anki durumuyla çakışıyor |
| Koltuk şu an başka bir istekte | 409 `reservation.seats_busy` | Aynı; istemci haritayı yenileyip yeniden deneyebilir |
| Rezervasyonun süresi dolmuş | 409 `reservation.expired` | 410 değil: kayıt duruyor ve okunabiliyor (`Expired`); "kaynak kalıcı olarak yok" demek yanlış olur |
| 5'ten fazla koltuk, satış dışı sefer, olmayan koltuk numarası | 422 | Biçim doğru, iş kuralı çiğneniyor |
| Boş ya da yinelenen koltuk listesi | 400 | Biçim hatası |

## Kanıt

`tests/TripWise.IntegrationTests/Reservations/` (gerçek SQL Server 2025 ve Redis, Testcontainers):

- `SeatHoldConcurrencyTests.Twenty_parallel_requests_for_the_same_seat_produce_exactly_one_winner`: 20 kullanıcı
  aynı anda aynı koltuk; tam 1 × 201, 19 × 409; veritabanında tek rezervasyon. İki kez koşar: Redis ayakta ve
  **Redis'e ulaşılamıyor** (uygulama, kimsenin dinlemediği bir Redis adresiyle başlatılır).
- `Overlapping_seat_sets_never_leave_a_partial_hold`: birbirine zincirleme değen 20 koltuk kümesi; kazananların
  kümeleri ayrık ve tutulan koltuklar **tam olarak** kazananların koltukları. Yine iki kez (Redis var / yok).
- `Database_layer_alone_rejects_a_hold_based_on_a_stale_seat_version`: yukarıdaki tablonun kodu; iki `DbContext`
  aynı koltuğu okur, ikincinin `SaveChanges`'i `DbUpdateConcurrencyException` fırlatır.
- `RedisSeatHoldLockTests`: ikinci alma `Busy`; çakışan küme kısmi kilit bırakmaz; başkasına geçmiş kilit silinmez.
- `ReservationFlowTests.Expired_hold_counts_as_free_…` ve `ReservationExpirationTests`: süre dolumu.

Testlerin gösterdiği şey doğruluktur (kaç istek kazandı, veritabanında ne kaldı). Yük altında gecikme ya da saniyede
istek sayısı ölçülmedi.

## Şunu sorarlarsa

**"Redis kilidi varken `RowVersion`'a neden gerek var?"**
Kilit süreye bağlıdır ve Redis kaybolabilir; ikisinde de kilit sessizce düşer. Doğruluğu verinin durduğu yerde
sağlamak gerekir. Tersinden soru daha ilginç: `RowVersion` varken Redis'e neden gerek var? Gerek yok; o yalnızca
veritabanına giden boşa işi azaltır. Kaldırılsa testler yine geçer (Redis'siz koşu bunu gösteriyor).

**"Redlock kullanmayı düşündün mü?"**
Redlock birden çok Redis düğümünde çoğunluk kilidi alır ve "kilit doğruluk için kullanılacaksa" tartışmalıdır
(saat kayması ve duraklama varsayımları). Burada kilit doğruluk için kullanılmadığından tek düğümde `SET NX PX`
yeterli; doğruluğu veritabanı veriyor.

**"İyimser eşzamanlılık çok çakışma olursa kötü çalışmaz mı?"**
Evet: herkes okur, biri yazar, diğerleri boşa çalışmış olur. Sıcak koltukta olan budur ve Redis katmanı tam bu
boşa çalışmayı keser. Çakışmanın bedeli burada küçüktür (bir okuma + bir başarısız `UPDATE`); kullanıcıya
"koltuk alındı" demek zaten doğru cevaptır, yeniden denemeye gerek yok.

**"Kullanıcı 5 koltuk seçti, biri alınmış. Kalan dördünü neden vermiyorsun?"**
Yan yana oturmak isteyen bir aile için dört koltuk istenen şey olmayabilir. Hep-ya-hiç daha az şaşırtır; hangi
koltukların alındığı hata mesajında döner, kullanıcı yeniden seçer.

**"Tutma süresi neden satırda, ayrı bir tabloda değil?"**
Koltuğun durumu tek bir yerde olunca "boş mu" sorusu tek satıra bakarak cevaplanır ve tek `RowVersion` her
değişikliği korur. Rezervasyon tarafında da `ExpiresAt` vardır; ikisi aynı anda, aynı transaction'da yazılır.

**"Deadlock olur mu?"**
İki istek çakışan koltukları ters sırayla güncellerse olabilirdi. EF Core aynı tabloya giden komutları anahtar
sırasına dizer, yani her transaction koltukları aynı sırayla kilitler. Yine de 1205 hatası yakalanır ve çakışma
gibi ele alınır (yeniden oku, yeniden dene). Testlerde deadlock'a rastlamadım; olmadığını kanıtlamış değilim.

**"Süre dolumu işi iki örnek olarak çalışırsa?"**
İkisi aynı rezervasyonu kapatmaya çalışır; ikincisi `Reservation.RowVersion` çakışması alır ve o kaydı atlar.

**"Saat farkı (clock skew) sorun olur mu?"**
`HeldUntil` uygulama sunucusunun saatiyle yazılır ve okunur. Sunucular arasında saniyelik fark, tutmanın birkaç
saniye erken ya da geç bitmesi demektir; çift satışa yol açmaz, çünkü koltuğu yeniden tutan `UPDATE` yine
`RowVersion` denetiminden geçer. Tek zayıf nokta ödeme anıdır; onu [08 numaralı not](08-idempotent-odeme.md)
anlatıyor (tahsilat sürerken koltuk el değiştirirse otomatik iade).
