# Arka plan işleri, outbox işleyici ve gözlemlenebilirlik

## Sorun

İstek geldiğinde yapılamayan ya da yapılmaması gereken iki iş var:

1. **Süresi dolan tutmaları kapatmak.** Kullanıcı koltuğu 10 dakikalığına tutar ve ödemeden gider. Kimse istek
   göndermediği için bunu bir isteğin içinde yapamayız; biri saate bakıp toparlamalı.
2. **Bilet e-postasını göndermek.** Ödeme isteği SMTP sunucusunu beklememeli, SMTP düştü diye de başarısız
   olmamalı. Ödeme "e-posta gönderilecek" notunu veritabanına yazar (outbox satırı, bkz. not 08), gönderimi başka
   biri yapar.

Üçüncü konu bunların üstüne gelir: bu işler kullanıcının görmediği yerde çalışır. Durduklarında hata sayfası çıkmaz;
yalnızca e-postalar gelmez. **Gözlemlenebilirlik** (observability), sistemin içinde ne olduğunu dışarıdan
sorabilmektir: iz (trace), metrik ve günlük (log).

## Arka plan işi: `BackgroundService`

.NET'te `BackgroundService`, uygulama açılırken başlayan ve kapanırken durdurulan uzun ömürlü bir görevdir. İki iş
de aynı taban sınıftan türer (`PeriodicBackgroundJob`):

- `PeriodicTimer` ile her aralıkta bir tur atar. Tur aralıktan uzun sürerse turlar üst üste binmez; bir sonraki tur
  önceki bitince başlar.
- Her tur **kendi DI kapsamında** (scope) çalışır. `DbContext` kapsamlıdır; tek bir `DbContext`'i saatlerce
  yaşatmak bellek sızdırır ve bayat veri okur.
- Turdaki hata yakalanır, günlüğe yazılır, döngü sürer. .NET'te `BackgroundService` içinden kaçan istisna
  varsayılan olarak **bütün süreci durdurur**; veritabanı 10 saniye erişilemez diye API'nin kapanması kabul
  edilemez.
- İlk tur rastgele bir gecikmeyle başlar (jitter). Üç kopya aynı anda açılırsa aynı saniyede aynı sorguyu atmasınlar.
- Aralık, toplu iş boyu ve aç/kapa ayarı yapılandırmadan gelir (`Jobs:ReservationExpiration`, `Jobs:Outbox`);
  geçersiz değer (ör. sıfır aralık) açılışta hata verir (`ValidateOnStart`), gece yarısı değil.

İş mantığı Infrastructure'daki işte değil, Application'daki serviste durur
(`IReservationExpirationService.ExpireDueAsync`). İş yalnızca "ne zaman" sorusunu yanıtlar; "ne" sorusu test
edilebilir bir serviste kalır.

## Birden fazla kopya: işin sahibi kim?

API üç kopya çalışırsa üç tane de arka plan işi çalışır. İki yol var:

| Yol | Nasıl | Bedeli |
|---|---|---|
| **Tek sahip** | Dağıtık kilit (Redis, `sp_getapplock`) ya da lider seçimi; işi yalnızca kilidi alan yapar | Kilit süresi, kilidi tutan çökünce ne olacağı, saat kayması; yeni bir hata sınıfı |
| **Zararsız tekrar** | Herkes çalışır; iş, iki kez yapılınca da doğru sonuç verecek biçimde yazılır | Biraz boşa giden sorgu |

İki iş için de **zararsız tekrar** seçildi, ama iki ayrı teknikle:

### Süre dolumu: iyimser eşzamanlılık

Her rezervasyon ayrı bir `SaveChanges` ile kapatılır. Rezervasyon ve koltuk satırlarında `RowVersion` vardır. İki
kopya aynı rezervasyonu aynı anda kapatmaya çalışırsa:

1. İkisi de satırı okur (sürüm 5).
2. Birincisi yazar: `UPDATE ... WHERE Id = @id AND RowVersion = 5` → 1 satır, sürüm 6 olur.
3. İkincisi aynı komutu çalıştırır → 0 satır → `DbUpdateConcurrencyException` → **atlar**, sıradakine geçer.

Sonuç: her rezervasyon tam bir kez kapanır, her koltuk tam bir kez bırakılır. Kilit yok, lider yok.

Ayrıca **doğruluk işe bağlı değildir** (not 07): süresi geçmiş tutma, iş hiç çalışmasa da boş sayılır ve satılabilir.
İş yalnızca kayıtları düzeltir (`Expired` durumu, koltuk haritasının temizliği). Bu yüzden "iş 30 saniye gecikti"
bir hata değildir ve tek sahip garantisine para harcamaya değmez.

İnce nokta: iş koltuğu bırakırken başka bir kullanıcı aynı koltuğu yeni tutmuş olabilir. İş, koltuğu yalnızca
**hâlâ o rezervasyona aitse** bırakır; `RowVersion` da araya giren değişikliği yakalar. Testi var
(`Expiration_racing_with_a_new_hold_never_releases_the_new_owner_s_seat`).

### Outbox: satırı sahiplenme (claim) ve kira süresi

E-posta için "ikisi de yapsın, biri kaybetsin" olmaz; kaybeden e-postayı çoktan göndermiştir. Burada satır
**gönderilmeden önce** tek bir işleyiciye ayrılmalı. Tek komut:

```sql
WITH due AS (
    SELECT TOP (@batchSize) ...
    FROM OutboxMessages WITH (UPDLOCK, READPAST, ROWLOCK)
    WHERE ProcessedAt IS NULL AND FailedAt IS NULL
      AND (NextAttemptAt IS NULL OR NextAttemptAt <= @now)
    ORDER BY OccurredAt, Id
)
UPDATE due
SET Attempts = Attempts + 1, NextAttemptAt = @leaseUntil
OUTPUT inserted.Id, inserted.Type, inserted.Payload, ...;
```

- `UPDLOCK`: seçilen satır güncelleme kilidiyle okunur; iki komut aynı satırı aynı anda seçemez.
- `READPAST`: başkasının kilitlediği satır **beklenmeden atlanır**. İşleyiciler birbirini bekletmez, her biri
  farklı satırları alır. (PostgreSQL'deki karşılığı `FOR UPDATE SKIP LOCKED`.)
- `OUTPUT`: seçme ve işaretleme tek komuttur; "önce SELECT, sonra UPDATE" arasındaki yarış penceresi yoktur.
- `NextAttemptAt = şimdi + 2 dk`: **kira süresi** (lease, görünmezlik zaman aşımı). Satır bu süre boyunca kimseye
  görünmez. İşleyici gönderip `ProcessedAt` yazarsa iş biter. İşleyici **çökerse** kimsenin bir şey temizlemesi
  gerekmez; süre dolunca satır kendiliğinden yeniden görünür. SQS'in "visibility timeout"u ile aynı fikir.

Neden transaction'ı açık tutup satırı kilitli bırakmıyoruz? Çünkü SMTP çağrısı saniyeler sürebilir; o süre boyunca
açık transaction ve satır kilidi tutmak, bağlantı havuzunu ve kilit yöneticisini ağ gecikmesine rehin vermektir.

**Çit (fencing):** kira süresi dolduktan sonra uyanan yavaş bir işleyici, satırı artık başka biri almışken sonuç
yazmaya kalkabilir. Sonuç yazan her komut `WHERE Attempts = @benimDenemem` koşulu taşır; deneme sayısı değiştiyse
0 satır güncellenir ve eski işleyici sessizce çekilir.

## En az bir kez teslim ve yinelenen e-posta

Akış: sahiplen → e-postayı gönder → `ProcessedAt` yaz. Gönderim ile işaretleme iki ayrı sistemdedir (SMTP ve SQL);
ikisini tek transaction'a koymanın yolu yoktur. İkisi arasında çökme olabilir:

| Sıra | Çökme anı | Sonuç |
|---|---|---|
| Önce işaretle, sonra gönder | arada | E-posta **hiç gitmez** (en çok bir kez) |
| Önce gönder, sonra işaretle | arada | E-posta **iki kez gider** (en az bir kez) |

Bilet için ikincisi seçilir: yinelenen e-posta can sıkar, gitmeyen bilet müşteri kaybettirir. **"Tam bir kez
teslim" yoktur**; yapılabilecek olan, en az bir kez teslim + yinelemenin zararsız olmasıdır.

Yinelemeyi zararsız kılan önlemler:

- `Message-ID` başlığı outbox satırının kimliğinden üretilir (`<kimlik>@outbox.tripwise.local`). Yeniden gönderim
  aynı kimliği taşır; posta sunucuları ve istemcilerin çoğu aynı `Message-ID`'li iletiyi tek gösterir. Garanti
  değildir, ama bedavadır.
- E-posta **bilgilendirmedir**, işlem değildir. İki kez gelen "biletiniz hazır" iletisi iki bilet üretmez; içerik
  aynı PNR ve aynı bilet numaralarıdır.
- Pencere dardır: yalnızca SMTP "tamam" dedikten sonra, `UPDATE` bitmeden çökülürse olur.

Dürüst cevap: bu projede yinelenen e-posta **olabilir**, nadirdir ve kabul edilmiştir. Para hareketi olsaydı
alıcıda idempotency anahtarı şart olurdu (not 08'deki ödeme gibi).

### Yeniden deneme ve kalıcı hata

| Durum | Ne olur |
|---|---|
| SMTP bağlantısı kurulamadı, zaman aşımı, `4xx` yanıtı | **Geçici.** `NextAttemptAt` ileri alınır: 10 sn, 20 sn, 40 sn … en çok 15 dk |
| SMTP `5xx` (ör. alıcı adresi reddedildi) | **Kalıcı.** `FailedAt` yazılır, bir daha denenmez |
| Bilinmeyen mesaj türü, bozuk JSON, rezervasyon bulunamadı | **Kalıcı.** Yeniden denemek sonucu değiştirmez |
| 8 deneme tükendi | **Kalıcı.** `FailedAt` yazılır |

- **Artan bekleme** (exponential backoff): SMTP sunucusu zorlanıyorsa her 5 saniyede bir yeniden yüklenmek onu
  daha da zorlar. Bekleme her denemede ikiye katlanır.
- **Zehirli mesaj** (poison message): asla başarılı olmayacak bir satır sonsuza dek denenirse kuyruğun başını
  tutar. `FailedAt` onu kuyruktan çıkarır; satır silinmez, `LastError` ile birlikte incelenmek üzere kalır
  (ölü mektup, dead letter). Dizin filtresi `ProcessedAt IS NULL AND FailedAt IS NULL` olduğundan işleyicinin
  sorgusu bu satırları hiç görmez.
- Uygulama kapanırken yarıda kalan satır **serbest bırakılır** (deneme sayısı geri alınır); kapanış bir hata
  denemesi sayılmaz.

### İptal e-postası

İptalde outbox satırı yoktu; eklendi (`reservation.cancelled`). Ödenmiş bir rezervasyon iptal edilince iade
kaydıyla **aynı `SaveChanges`** içinde yazılır. Ödenmemiş taslağın iptalinde satır yazılmaz: kullanıcıya bilet
gönderilmemişti, "iptal edildi" demek gürültü olur.

İşleyici e-postayı **gönderim anında** veritabanından okuyarak kurar; outbox yükü yalnızca kimlikleri taşır. Böylece
yük küçük kalır ve kişisel veri (ad, e-posta) ikinci bir tabloda kopyalanmaz.

## BackgroundService mi, Hangfire mı?

Hangfire: işleri veritabanında saklayan, yeniden deneyen, zamanlayan ve bir yönetim paneli sunan kütüphane.

| | `BackgroundService` | Hangfire |
|---|---|---|
| Bağımlılık | Yok (çatıda var) | Paket + kendi tabloları (`HangFire.*` şeması) |
| Kalıcı iş kuyruğu | Yok; bellekte | Var |
| Yeniden deneme, zamanlama, panel | Kendin yazarsın | Hazır |
| Çoklu kopya | Kendin çözersin | Dağıtık kilitle çözer |

**Hangfire eklenmedi.** Gerekçe: Hangfire'ın asıl sattığı şey kalıcı iş kuyruğudur ve bizde o zaten var: **outbox
tablosu**. Mesaj, ödemeyle aynı transaction'da yazılıyor; Hangfire'a `Enqueue` etmek ya ikinci bir transaction
demektir (ödeme yazıldı, iş kuyruğa girmedi → outbox'ın çözdüğü sorunun ta kendisi) ya da Hangfire tablolarını aynı
transaction'a sokmak. İki iş de "her N saniyede tabloya bak" biçiminde; bunun için 100 satırlık bir taban sınıf
yetiyor.

Ne zaman Hangfire (ya da Quartz) eklerdim: **kullanıcı tetiklemeli, uzun süren, ertelenmiş işler** çoğalınca (rapor
üretimi, toplu iade, "yarın 09:00'da hatırlat"), cron ifadeleri gerekince, operasyon ekibi panelden iş yeniden
başlatmak isteyince. O noktada kendi yazdığın zamanlayıcı kötü bir Hangfire'a dönüşmeye başlar.

Ölçek büyürse sıradaki adım Hangfire değil **mesaj aracısıdır** (RabbitMQ, Azure Service Bus): outbox işleyici
e-postayı kendisi göndermez, mesajı aracıya yayınlar; e-posta, SMS, muhasebe ayrı tüketiciler olur. Outbox tablosu
yine kalır; değişen yalnızca işleyicinin ne yaptığıdır.

## Gözlemlenebilirlik

Üç sinyal, üç ayrı soru:

| Sinyal | Soru | Örnek |
|---|---|---|
| **Metrik** | Ne kadar, ne sıklıkta? (toplam, ucuz, uzun süre saklanır) | "Son 5 dakikada 409 oranı %12" |
| **İz** (trace) | Bu **tek** istek zamanını nerede harcadı? | "Ödeme 360 ms sürdü, 53 ms'si şu SELECT" |
| **Günlük** (log) | Tam olarak ne oldu? | "Outbox mesajı kalıcı olarak başarısız: 550 mailbox unavailable" |

Üçü **iz kimliği** (trace id) ile birbirine bağlanır: Serilog her satıra `@tr` yazar, hata yanıtındaki
`ProblemDetails.traceId` aynı kimliktir. Kullanıcı "şu hatayı aldım" deyip kimliği verdiğinde o isteğin izi ve
bütün günlük satırları bulunur.

**OpenTelemetry** (OTel): bu sinyalleri üretmenin ve taşımanın satıcıdan bağımsız standardı. Uygulama OTLP
protokolüyle bir adrese gönderir (`OTEL_EXPORTER_OTLP_ENDPOINT`); karşıda Grafana da olur, Jaeger da, Datadog da.
Kod değişmez. Adres boşsa dışa aktarım kapalıdır.

### İzler

Otomatik araçlar (instrumentation): ASP.NET Core (gelen istek), `HttpClient` (giden istek, ör. Ollama), SqlClient
(her SQL komutu), StackExchange.Redis (her Redis komutu). Bir ödeme isteğinin izinde şunlar görünür:

```
POST api/reservations/{id}/payments                     360 ms
├─ INSERT IdempotencyRecords                              10 ms
├─ SELECT Reservations ...                                 8 ms
├─ INSERT Payments                                         9 ms
├─ INSERT OutboxMessages (transaction)                    26 ms
└─ ...
outbox.process ticket.issued        (0,9 sn sonra)      302 ms
├─ SELECT Reservations ...                                 2 ms
├─ smtp.send                                             233 ms
└─ UPDATE OutboxMessages                                  18 ms
```

Son üç satır başka bir zamanda, belki başka bir kopyada çalışır; yine de **aynı izdedir**. Bunu sağlayan: outbox
satırı yazılırken o anki iz bağlamı (`traceparent`, W3C biçimi) satırın `TraceParent` sütununa kaydedilir; işleyici
kendi kapsamını (span) bu ebeveyne bağlar. Mesaj kuyruklarında başlıkla yapılan şeyin tablodaki karşılığı. Faydası:
"ödedim ama e-posta gelmedi" şikâyetinde tek izde hem ödeme hem gönderim (ya da gönderim hatası) görülür.

Alınan kararlar:

- **EF Core değil SqlClient aracı.** İkisi birden açılırsa her sorgu iki kapsam üretir. SqlClient, ham SQL ve
  `ExecuteUpdate` dahil her komutu görür.
- **Yoklama gürültüsü atılır.** İşleyici 5 saniyede bir "bekleyen var mı" diye sorar; her biri köksüz bir SQL
  kapsamı olurdu (günde 17 bin boş iz). Örnekleyici (sampler), ebeveyni olmayan istemci kapsamlarını düşürür; bir
  isteğin ya da outbox mesajının altındaki SQL kapsamları kalır.
- **Sağlık denetimleri izlenmez** (`/health/*`); Docker saniyede bir çağırır.

### Metrikler: hangisi neyi yakalar

Hazır gelenler: istek süresi histogramı (`http.server.request.duration`: yol, durum kodu), çalışma zamanı (GC,
iş parçacığı havuzu), `HttpClient`. Bunlar "API yavaş mı, hata veriyor mu" sorusunu yanıtlar ama **işin** sağlıklı
olup olmadığını söylemez. Onun için özel metrikler (`Meter` adı `TripWise`):

| Metrik | Tür | Yakaladığı şey |
|---|---|---|
| `tripwise.seats.held` | sayaç | Satış hunisinin girişi. Düşerse arama ya da koltuk haritası bozuk |
| `tripwise.seats.released{reason}` | sayaç | `expired` / `held` oranı: tutup ödemeden gidenler. Yükselirse ödeme adımında sorun var |
| `tripwise.seat_holds.conflicts{reason}` | sayaç | `lock_busy`: Redis kilidi dolu. `seat_unavailable`: koltuk dolu okundu. `row_version`: **son savunma hattı devreye girdi** |
| `tripwise.reservations.expired` | sayaç | Süre dolumu işi çalışıyor mu? Düzleşirse iş durmuş |
| `tripwise.payments{outcome}` | sayaç | `succeeded`, `declined`, `timeout`, `compensated`, `rejected`, `error` |
| `tripwise.payments.idempotent_replays` | sayaç | Saklanan yanıtın döndüğü istekler |
| `tripwise.payments.gateway.duration` | histogram | Sağlayıcı yavaşlıyor mu (zaman aşımından **önce** görülür) |
| `tripwise.outbox.pending`, `.failed` | ölçer | Kuyruk boyu ve ölü mektup sayısı |
| `tripwise.outbox.oldest_pending.age` | ölçer | En eski bekleyen mesajın yaşı |
| `tripwise.outbox.delivery.lag` | histogram | Yazılma ile gönderilme arası süre |
| `tripwise.outbox.messages{type,outcome}` | sayaç | `sent`, `retried`, `failed` |

Okuma örnekleri:

- **409 oranı yüksek, `seat_unavailable` baskın:** koltuk haritası bayat; kullanıcılar dolu koltuğa tıklıyor.
  Arayüz haritayı daha sık yenilemeli.
- **`row_version` sıfırdan büyük:** Redis kilidi atlanmış (Redis düşmüş ya da kilit süresi dolmuş) ve veritabanı
  çift satışı engellemiş. Sistem doğru çalışıyor, ama birinci savunma hattına bakılmalı.
- **`timeout` artıyor, `compensated` sıfır değil:** sağlayıcı yavaş; tahsil edilip iade edilen ödemeler var.
  Her `compensated` bir müşteri hizmetleri çağrısı adayıdır.
- **Yeniden oynatma patladı:** istemci hata döngüsünde ya da ağ kötü. Sıfır olması da şüphelidir: hiçbir istemci
  yeniden denemiyorsa anahtar belki hiç tekrar kullanılmıyordur.
- **En eski mesajın yaşı 15 dakikayı geçti:** işleyici durmuş ya da SMTP düşmüş. Kuyruk **boyu** yerine **yaşa**
  alarm kurulur: 500 mesajlık kuyruk 10 saniyede eriyorsa sorun yoktur; tek mesaj bir saattir bekliyorsa vardır.
- **`outbox.failed` > 0:** bir insan bakmalı. Otomatik düzelmez.

Etiket (label) kuralı: **düşük kardinalite**. Etiket değerleri küçük, sabit bir kümeden gelir (`outcome`, `reason`,
`type`). Kullanıcı kimliği, PNR ya da sefer kimliği etiket olmaz; her yeni değer yeni bir zaman serisidir ve metrik
deposunu şişirir. Tek tek kayıtlar iz ve günlüğün işidir.

Çoklu kopya ayrıntısı: sayaçlar kopya başına sayılır ve toplanır (`sum`). Kuyruk boyu ise veritabanından okunur;
her kopya **aynı** sayıyı bildirir. Toplarsan üç kopyada üç katını görürsün; panoda `max` alınır.

### Grafana

`docker compose --profile observability up -d` ile `grafana/otel-lgtm` açılır: tek konteynerde OTel Collector,
Prometheus (metrik), Tempo (iz), Loki (günlük) ve Grafana. Geliştirme içindir; üretimde bunlar ayrı servislerdir.
Pano repoda JSON olarak durur (`observability/grafana/dashboards`) ve açılışta kendiliğinden yüklenir
(provisioning). Pano elle tıklanarak yapılıp bir sunucuda bırakılırsa kimse neyin neden değiştiğini bilemez; dosya
olursa kod gibi gözden geçirilir.

Panodaki satırlar: özet (istek hızı, p95, 409 oranı, ödeme başarı oranı, kuyruk, ölü mektup), HTTP (uç noktaya göre
hız ve gecikme, yanıt kodları), koltuk tutma (tutulan/bırakılan, çakışma nedenleri), ödeme (sonuçlar, yeniden
oynatma, sağlayıcı gecikmesi), outbox (kuyruk, yaş, teslim gecikmesi, sonuçlar, süresi dolan rezervasyonlar).

## Kanıt

Tümleşik testler gerçek SQL Server'a (Testcontainers) ve test içinde çalışan sahte bir SMTP sunucusuna karşı koşar
(`tests/TripWise.IntegrationTests/BackgroundJobs`):

- `Running_job_expires_due_reservations_and_frees_their_seats_on_its_own`: iş kendi zamanlayıcısıyla çalışır,
  süresi dolan rezervasyon `Expired` olur, koltuklar boşalır.
- `Parallel_job_instances_expire_each_reservation_and_release_each_seat_exactly_once`: birkaç iş aynı anda;
  her rezervasyon bir kez kapanır.
- `Two_api_replicas_processing_in_parallel_send_each_message_exactly_once`: iki işleyici aynı kuyruğu paralel
  boşaltır; sahte SMTP her mesajı tam bir kez alır.
- `Concurrent_claims_never_hand_the_same_row_to_two_claimers`: sahiplenme komutu yarışta aynı satırı iki kez vermez.
- `Transient_smtp_failure_is_retried_with_a_growing_delay_and_then_delivered_once`: SMTP `451` döner; satır
  bekletilir, bekleme büyür, sonunda bir kez teslim edilir.
- `Permanent_smtp_rejection_marks_the_row_failed_and_it_is_never_retried`: SMTP `550` döner; `FailedAt` yazılır.
- `Message_that_keeps_failing_is_marked_failed_after_the_attempt_limit`,
  `Row_claimed_by_a_crashed_processor_becomes_visible_again_when_the_lease_ends`,
  `Email_is_sent_in_the_same_trace_as_the_payment_request_that_queued_it`.

## Şunu sorarlarsa

**"Outbox'a neden gerek var, ödeme bitince e-postayı gönderseniz?"**
İki ayrı sisteme (veritabanı, SMTP) tek transaction'da yazılamaz. Önce kaydedip sonra gönderirsem arada çökünce
e-posta kaybolur; önce gönderip sonra kaydedersem kayıt başarısız olunca var olmayan bir bilet için e-posta gitmiş
olur. Outbox, "gönderilecek" bilgisini iş verisiyle aynı transaction'a koyar; ya ikisi de vardır ya hiçbiri.

**"E-posta iki kez gidebilir mi?"**
Evet. Gönderim başarılı olup satır işaretlenmeden süreç çökerse kira süresi dolunca yeniden gönderilir. En az bir
kez teslimin bedeli budur. `Message-ID` sabit tutularak etkisi azaltılır; e-posta bilgilendirme olduğu için zararı
yoktur. Hiç gitmemesi daha kötüdür.

**"İki işleyici aynı satırı alırsa?"**
Alamaz: seçme ve işaretleme tek `UPDATE ... OUTPUT` komutudur, `UPDLOCK` ile. `READPAST` sayesinde ikinci işleyici
beklemez, sıradaki satırları alır. Testi var.

**"İşleyici satırı aldı ve çöktü. Satır sonsuza dek kilitli mi kalır?"**
Hayır; kilit değil kira var. `NextAttemptAt` iki dakika sonrasını gösterir, süre dolunca satır yeniden görünür.
Temizlik işi gerekmez.

**"Kira süresi gönderimden kısaysa?"**
Satır ikinci bir işleyiciye görünür ve e-posta iki kez gidebilir. Bu yüzden kira (2 dk) SMTP zaman aşımından
(10 sn) çok uzundur. Geciken birinci işleyicinin sonucu çit koşuluyla (`Attempts` eşleşmesi) reddedilir.

**"Mesajların sırası korunuyor mu?"**
Hayır, garanti yok: paralel işleyiciler ve yeniden denemeler sırayı bozar. Bilet ve iptal e-postası nadiren ters
gelebilir. Sıra gerekseydi aynı rezervasyonun mesajları tek işleyiciye bölümlenirdi (partition key) ya da
tüketici, eski olayı yok sayardı.

**"Yoklama (polling) yerine neden olay tabanlı değil?"**
SQL Server'da tabloya yazılınca uygulamayı uyandıran basit ve güvenilir bir mekanizma yok (Service Broker ve
`SqlDependency` var ama kırılganlar). 5 saniyelik yoklama, dizinli ve çoğu zaman boş dönen tek bir sorgudur;
e-posta için 5 saniye gecikme kabul edilir. Gecikme önemliyse ödeme isteği bellekte bir işaret (`Channel`) ile
işleyiciyi dürtebilir; yoklama yine güvenlik ağı olarak kalır.

**"Outbox tablosu sonsuza dek büyümez mi?"**
Büyür. İşlenmiş satırları (ör. 30 günden eski) silen bir temizlik işi gerekir; bu projede yok, bilinçli olarak
kapsam dışı. Filtreli dizin sayesinde büyüme işleyicinin sorgusunu yavaşlatmaz.

**"Süre dolumu işi iki kopyada aynı anda çalışırsa?"**
İkisi de aynı rezervasyonları okur; her biri için ilk yazan kazanır, ikincisi `RowVersion` uyuşmazlığıyla atlar.
Kilit kullanmadım çünkü iş idempotent ve doğruluk ona bağlı değil; dağıtık kilit yeni hata türleri getirirdi.

**"Ne zaman tek sahip (lider) gerekir?"**
İş idempotent yapılamıyorsa ya da pahalıysa: dış bir API'ye günde bir kez rapor göndermek, fatura kesmek. O zaman
`sp_getapplock` (zaten elimizde SQL Server var) ya da Redis kilidi ve çit belirteci (fencing token) kullanırdım.

**"Arka plan işinde hata olursa?"**
Tur içinde yakalanır, günlüğe yazılır, sonraki turda yeniden denenir. Yakalanmasaydı .NET süreci durdururdu.
Sürekli hata veriyorsa metrikten görülür: süresi dolan sayacı düzleşir, outbox yaşı büyür.

**"Metrik ile günlük farkı? Neden her şeyi günlüğe yazıp saymıyorsunuz?"**
Günlük olay başına maliyetlidir (saklama, arama); metrik sabit maliyetlidir (bir sayı, ne kadar istek gelirse
gelsin). Oran, yüzdelik ve alarm için metrik; "bu istekte ne oldu" için günlük ve iz.

**"Neden ortalama değil p95?"**
Ortalama, yavaş azınlığı gizler: 95 istek 50 ms, 5 istek 5 sn ise ortalama 300 ms'dir ve kimse 300 ms yaşamamıştır.
p95 "kullanıcıların %5'i bundan kötüsünü gördü" der. Histogram bu yüzden vardır.

**"İz örneklemesi (sampling)?"**
Burada her istek izlenir (geliştirme). Üretimde hepsini saklamak pahalıdır; baş tabanlı örnekleme (ör. %10) ya da
kuyruk tabanlı (hatalı ve yavaş izleri tut, gerisinden örnekle) kullanılır. Metrikler örneklenmez, bu yüzden
oranlar doğru kalır.

**"Günlükler de Grafana'ya gidiyor mu?"**
Hayır; günlükler stdout'a JSON olarak yazılır ve iz kimliği taşır. Üretimde konteyner günlüklerini bir toplayıcı
(ör. Alloy, Fluent Bit) Loki'ye taşır. Uygulamanın günlükleri ağ üzerinden kendisinin göndermesi, günlük hedefi
düştüğünde uygulamayı etkileyen bir bağımlılık yaratır.
