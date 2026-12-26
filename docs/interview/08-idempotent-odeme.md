# İdempotent ödeme

## Sorun

Ödeme isteği ağda kaybolabilir, zaman aşımına uğrayabilir ya da kullanıcı düğmeye iki kez basabilir. İstemci
"gitti mi, gitmedi mi" bilemediğinde yapabileceği tek şey yeniden göndermektir. Sunucu her gelen isteği yeni bir
ödeme sayarsa karttan iki kez çekilir.

**İdempotent** işlem: bir kez de yapsan on kez de yapsan sonucu aynı olan işlem. `GET` ve `PUT` doğası gereği
böyledir; `POST /payments` değildir. Onu idempotent yapmak bizim işimiz.

Kapatılması gereken dört ayrı delik var:

1. Aynı istek art arda iki kez gelir (yeniden deneme).
2. Aynı istek **aynı anda** iki kez gelir (yarış).
3. Kullanıcı çift tıklar ve istemci her tıklamaya **farklı** anahtar üretir.
4. Tahsilat yapılır ama sonucu yazamayız (zaman aşımı, çökme, koltuğun elden gitmesi).

## Sözleşme

`POST /api/reservations/{id}/payments`, `Idempotency-Key` başlığı zorunlu (istemci her ödeme **denemesi** için bir
kez üretir, ör. UUID; yeniden denemelerde aynısını gönderir).

| Durum | Yanıt |
|---|---|
| Anahtar yok ya da geçersiz | 400 |
| İlk istek, kart geçti | 200 + ödeme ve kesinleşmiş rezervasyon |
| Aynı anahtar + aynı istek (iş bitmiş) | İlk yanıtın aynısı + `Idempotent-Replayed: true` |
| Aynı anahtar + aynı istek (iş sürüyor) | 409 `payment.in_progress` |
| Aynı anahtar + **farklı** istek | 422 `idempotency.key_reused` |
| Kart reddedildi | 402 `payment.declined` (saklanır; aynı anahtar aynı reddi döner) |
| Sağlayıcı yanıt vermedi | 503 `payment.gateway_timeout` (saklanmaz; aynı anahtarla yeniden denenir) |
| Tahsilat sürerken rezervasyon değişti | 409 `payment.reservation_changed` (tahsilat iade edilir) |

Kod seçimlerinin gerekçesi:

- **422, 409 değil** (anahtar uyuşmazlığı): 409 "biraz sonra yeniden dene, olabilir" der. Burada yeniden denemek
  sonucu değiştirmez; istemci anahtarı yanlış kullanmıştır ve yeni anahtar üretmelidir.
- **409** (iş sürüyor): gerçekten geçici bir çakışmadır; aynı anahtarla yeniden deneyen istemci sonunda saklanan
  yanıtı alır.
- **402** (kart reddi): istek doğru, sunucu sağlam, ödeme alınamadı. Stripe da kart hatalarında 402 kullanır.
  Projenin hata tiplerine `PaymentRequired` eklendi.
- **503** (zaman aşımı): sonuç bilinmiyor; "başarısız" demek yalan olurdu.

"Aynı istek mi" sorusu gövdenin ham baytlarıyla değil, alanlardan kurulan bir SHA-256 özetiyle yanıtlanır
(`PaymentRequestHash`): rezervasyon kimliği + kart alanları. Böylece JSON'daki boşluk ya da kart numarasındaki
ayraç farkı "farklı istek" sayılmaz.

## Çözüm: dört adım, her adımda ayrı koruma

Kod: `Application/Features/Payments/PaymentService.cs`.

### 1. Anahtarı sahiplen

`IdempotencyRecord` satırı **doğrudan eklenir**; `(UserId, Key)` üzerinde benzersiz indeks vardır.

"Önce bak, yoksa ekle" yapılmaz, çünkü o da bir check-then-act yarışıdır: iki istek aynı anda bakar, ikisi de "yok"
görür. Doğrudan eklenince yarışı veritabanı çözer: biri ekler, diğeri benzersizlik ihlali (hata 2601) alır.
İhlal alan istek var olan satırı okur ve tablodaki dört durumdan birine düşer.

Bu, 1. ve 2. deliği kapatır.

### 2. Rezervasyonu sahiplen

Anahtar farklıysa 1. adım hiçbir şey yakalamaz. Bu yüzden tahsilata gitmeden önce `Pending` durumunda bir `Payment`
satırı yazılır ve `Payments` tablosunda şu indeks vardır:

```sql
CREATE UNIQUE INDEX IX_Payments_ReservationId_Pending ON Payments (ReservationId) WHERE Status = N'Pending';
```

"Bir rezervasyonun aynı anda en çok bir bekleyen ödemesi olabilir." İkinci istek bu satırı yazamaz ve sağlayıcıya
hiç gitmeden 409 alır. Bu, 3. deliği kapatır. (Bu indeks için bir migration ekledim: `AddPendingPaymentGuard`.)

### 3. Tahsil et

Sağlayıcı çağrısı sırasında **açık veritabanı transaction'ı yoktur**. Dış çağrı saniyeler sürebilir; o süre boyunca
bağlantı ve kilit tutmak, yavaşlayan bir ödeme sağlayıcısının veritabanını da kilitlemesi demektir. 1. ve 2. adımın
satırları bu yüzden önce ve ayrı ayrı commit edilir; "sahiplenme" kilitle değil, yazılmış satırla ifade edilir.

Sağlayıcıya da bir idempotency anahtarı gider (`tripwise:<kullanıcı>:<anahtar>`). Gerçek sağlayıcılar (Stripe,
iyzico) aynı anahtarla gelen ikinci tahsilat isteğinde yeni tahsilat yapmaz, ilkini döner; sahte servis de böyle
davranır. 4. deliğin yarısını bu kapatır.

### 4. Kesinleştir

Tek transaction'da:

- `Payment` → `Succeeded`, sağlayıcı referansı
- `Reservation` → `Confirmed`, bilet numaraları (`TW-<PNR>-01`, …)
- `TripSeat` → `Sold`
- `OutboxMessage` (`ticket.issued`)
- `IdempotencyRecord` → saklanan yanıt

Hepsi ya birlikte yazılır ya hiçbiri. "Rezervasyon kesinleşti ama yanıt saklanmadı" ya da "bilet kesildi ama
e-posta kuyruğa girmedi" olamaz.

## Outbox neden var

E-postayı ödeme isteğinin içinde göndermek iki soruna yol açar: SMTP yavaşsa ödeme yanıtı gecikir; SMTP hata
verirse ya ödemeyi geri almak (saçma) ya da e-postayı kaybetmek gerekir. Mesajı bir kuyruğa (ör. RabbitMQ) atmak da
aynı sorunu taşır: veritabanı commit'i ile kuyruğa yazma **iki ayrı sistemdir**, ikisi birden atomik olamaz.

Outbox deseni: gönderilecek mesaj, iş verisiyle **aynı veritabanı transaction'ında** bir tabloya yazılır. Ayrı bir
iş bu tabloyu okuyup gönderir ve işaretler. Gönderim en az bir kez (at-least-once) olur; iş çökerse yeniden
gönderir, bu yüzden alıcı tarafın da idempotent olması gerekir. Bu oturumda yalnızca satır yazıldı; gönderen iş
başka bir oturumun.

## Yarış koşulu adım adım

Aynı anahtarla iki eşzamanlı istek (A ve B):

| Adım | A | B | Veritabanı |
|---|---|---|---|
| 1 | `INSERT IdempotencyRecords` → başarılı | | kayıt: yanıt yok ("sürüyor") |
| 2 | | `INSERT IdempotencyRecords` → **benzersizlik ihlali** | |
| 3 | | Kaydı okur: özet aynı, yanıt yok → **409** `payment.in_progress` | |
| 4 | `INSERT Payments (Pending)` | | bekleyen ödeme: 1 |
| 5 | Sağlayıcı: tahsilat | | |
| 6 | Tek transaction: ödeme, rezervasyon, koltuklar, outbox, saklanan yanıt | | kayıt: yanıt 200 |
| 7 | **200** | | |
| 8 | | Aynı anahtarla yeniden dener → saklanan yanıt, **200** + `Idempotent-Replayed` | |

Farklı anahtarlarla çift tıklama (A: anahtar K1, B: anahtar K2): ikisi de 1. adımı geçer. 4. adımda biri `Pending`
satırını yazar; diğeri `IX_Payments_ReservationId_Pending` ihlali alır, kendi idempotency kaydını siler (anahtar
yakılmaz) ve 409 döner. Sağlayıcıya tek istek gider.

## Tahsilat yapıldı ama yazamadık

Dış sistemle veritabanı arasında dağıtık transaction yok; bu yüzden "para çekildi, satış yazılamadı" durumu
tasarımla **kaldırılamaz**, yalnızca ele alınır. Üç biçimi var:

**Sağlayıcı yanıt vermedi (zaman aşımı).** Tahsilat yapılmış da olabilir, yapılmamış da. Yanıt saklanmaz, idempotency
kaydı silinir, 503 döner. İstemci aynı anahtarla yeniden dener; sağlayıcıya aynı anahtar gittiği için tahsilat
yapılmışsa o döner, yapılmamışsa şimdi yapılır. Sahte servisin `4000 0000 0000 0051` kartı tam bunu taklit eder:
ilk çağrıda parayı çeker ve yanıtı "kaybeder".

**Tahsilat sürerken koltuk elden gitti.** Ödeme, sürenin son saniyelerinde başladıysa sağlayıcı yanıtını beklerken
süre dolabilir ve koltuğu başkası tutabilir. 4. adımın `SaveChanges`'i `RowVersion` çakışmasıyla düşer. Bu durumda
**telafi (compensation)** çalışır: tahsilat sağlayıcıdan iade edilir, ödeme `Refunded` olur, sonuç idempotency
kaydına saklanır ve 409 döner. İade çağrısının anahtarı ödeme kimliğine bağlıdır (`refund:<ödemeId>`); iki kez
iade edilemez.

**Süreç çöktü.** Idempotency kaydı "sürüyor" durumunda kalır. Kayıt 60 saniyeden eskiyse (`Payments:ProcessingTimeoutSeconds`)
yeni istek işlemi devralır: koşullu tek bir `UPDATE` (`WHERE Id = … AND ResponseStatusCode IS NULL AND CreatedAt = @eski`)
ile; aynı anda devralmaya çalışan iki istekten yalnızca biri 1 satır günceller. Devralan istek sağlayıcıya aynı
anahtarla gider.

## Bilinen açıklar (dürüst liste)

- **Mutabakat işi yok.** Zaman aşımından sonra istemci hiç yeniden denemezse ve tahsilat yapılmışsa, para çekilmiş
  ama bilet kesilmemiş olur. Gerçek sistemde bunu sağlayıcının webhook'u ya da "sonucu belirsiz ödemeleri sağlayıcıya
  sor" işi kapatır. `Payment` satırları (`Failed: gateway_timeout`) bu işin girdisi olacak biçimde duruyor; iş
  yazılmadı.
- **Telafi iadesi de başarısız olabilir.** O durumda ödeme `Succeeded` kalır ve `Critical` düzeyinde günlük yazılır;
  elle müdahale gerekir.
- **"Ölü" sanılan sahip yaşıyorsa.** 60 saniyeden uzun duraklayıp uyanan bir süreç, devralınmış işlemi sürdürmeye
  çalışabilir (dağıtık kilitlerin klasik sorunu). İkisi de sağlayıcıdan aynı tahsilatı alır; biri kesinleştirir,
  diğeri aynı sağlayıcı referansını ikinci kez yazamaz (benzersiz indeks) ve **iade etmeden** çekilir. Bu yol kodda
  var ama testle sınanmadı.
- **Kart numarası API'ye geliyor.** Gerçek sistemde kart bilgisi tarayıcıdan doğrudan sağlayıcıya gider, API yalnızca
  bir belirteç (token) görür; PCI DSS kapsamı böyle daraltılır. Burada sahte servis kartı numarasından tanıdığı için
  numara API'den geçiyor. Saklanmıyor ve günlüğe yazılmıyor; idempotency kaydında yalnızca isteğin özeti duruyor.
- **Idempotency kayıtları silinmiyor.** Gerçek sistemde 24 saat gibi bir saklama süresi ve temizleyen bir iş olur.

## Denenen ve elenen seçenekler

**"Önce bak, yoksa ekle".** Yarış: iki istek de "yok" görür. Benzersiz indeks + doğrudan ekleme bunu çözer.

**Redis'te `SET NX` ile anahtar kilidi.** Hızlıdır, ama kilit ile iş verisi ayrı sistemlerde olur: yanıtı saklamak ile
rezervasyonu kesinleştirmek aynı transaction'a giremez. Redis kaybolursa "bu anahtar işlendi mi" bilgisi de kaybolur
ve ikinci tahsilat mümkün olur. Para söz konusu olduğunda kayıt, paranın kaydıyla aynı yerde durmalı.

**Tüm işlemi tek transaction'da yapmak (sağlayıcı çağrısı dahil).** Yarışları kendiliğinden çözer, ama dış çağrı
boyunca transaction açık kalır. Sağlayıcı 10 saniye yanıt vermezse 10 saniye kilit ve bağlantı tutulur.

**`sp_getapplock` ile rezervasyon başına kilit.** Aynı sakınca: kilidin transaction boyunca tutulması gerekir, yani
yine dış çağrı sırasında açık transaction. (Katalog tarafında sefer çakışması için kullanılıyor; orada dış çağrı
yok.)

**Yalnızca `Reservation.RowVersion`'a güvenmek.** Çift tıklamada iki istek de tahsilata gider, biri kesinleştirirken
çakışma alır. Çift satış olmaz ama çift **tahsilat** olur ve iade gerekir. `Pending` indeksi çakışmayı tahsilattan
önceye çeker.

**Kart reddini saklamamak.** Aynı anahtarla yeniden deneyince bankaya ikinci bir provizyon isteği giderdi. Red kesin
bir sonuçtur; saklanır. Başka kartla denemek zaten farklı bir istektir ve yeni anahtar ister.

## Sahte ödeme servisi

`Infrastructure/Payments/FakePaymentGateway.cs`, `IPaymentGateway` arkasında. Davranış kart numarasına göre
belirlenir, rastgelelik yoktur:

| Kart | Davranış |
|---|---|
| `4242 4242 4242 4242` (ve listede olmayan geçerli her numara) | Başarılı |
| `4000 0000 0000 0002` | Reddedilir (`card_declined`) |
| `4000 0000 0000 9995` | Reddedilir (`insufficient_funds`) |
| `4000 0000 0000 0044` | Hiç yanıt vermez; tahsilat yok |
| `4000 0000 0000 0051` | Tahsilat yapılır, yanıt kaybolur; aynı anahtarla sonraki çağrı tahsilatı döner |
| `4000 0000 0000 0069` | Başarılı ama yavaş (1,5 sn); yarış testleri için |
| Son kullanma tarihi geçmiş herhangi bir kart | Reddedilir (`expired_card`) |

## Kanıt

`tests/TripWise.IntegrationTests/Reservations/PaymentIdempotencyTests.cs` (gerçek SQL Server). "Tek tahsilat" iddiası
hem kendi tablomuzdan hem sahte sağlayıcının tuttuğu tahsilat listesinden doğrulanır.

- `Parallel_requests_with_the_same_key_charge_exactly_once`: 12 eşzamanlı istek, aynı anahtar, yavaş kart. Sağlayıcıda
  tam 1 tahsilat; yanıtlar yalnızca 200 (hepsinin gövdesi aynı) ya da 409 `payment.in_progress`; tek ödeme satırı,
  tek outbox mesajı.
- `Parallel_requests_with_different_keys_for_one_reservation_charge_exactly_once`: 12 eşzamanlı istek, 12 farklı
  anahtar. Tam 1 tahsilat, tam 1 × 200.
- `Same_key_and_same_request_replays_the_stored_response_without_a_second_charge`: gövde bayt bayt aynı.
- `Same_key_with_a_different_request_returns_422_and_charges_nothing_more`.
- `Declined_card_returns_402_is_replayed_for_the_same_key_and_does_not_extend_the_hold`.
- `Gateway_timeout_returns_503_and_the_same_key_can_be_retried_without_a_double_charge`: yanıtı kaybolan tahsilat,
  aynı anahtarla yeniden denemede tek tahsilat olarak kalır.
- `Charge_is_refunded_when_the_seat_is_lost_while_the_gateway_call_is_in_flight`: telafi; tam iade, hiçbir şey yarım
  yazılmaz.
- `Abandoned_in_progress_record_is_taken_over_after_the_processing_timeout`: çökmüş işlemin devralınması.
- `Successful_payment_confirms_the_reservation_issues_tickets_and_writes_the_outbox_row`.

## Şunu sorarlarsa

**"Anahtarı neden sunucu değil istemci üretiyor?"**
Yeniden denemeyi yapan istemcidir; "bu, az önceki isteğin aynısı" bilgisini yalnızca o bilir. Sunucu gövdeden
anahtar türetseydi, kullanıcının bilerek yaptığı iki ayrı ödemeyi (aynı kart, aynı tutar) ayırt edemezdi.

**"Aynı anahtar farklı gövdeyle gelirse neden saklanan yanıtı dönmüyorsun?"**
İstemci farklı bir şey istemiş ama eski bir şeyin sonucunu almış olurdu ve bunu fark etmezdi. Hata vermek, bozuk
istemciyi görünür kılar.

**"Exactly-once mümkün mü?"**
Hayır; ağ üzerinden bir işlemi tam bir kez iletmek garanti edilemez. Yapılan şey: en az bir kez gönder + alıcıyı
idempotent yap. Sonuç dışarıdan "tam bir kez etkili" görünür. Ödemede alıcı sağlayıcıdır (anahtar), outbox'ta alıcı
e-posta işidir.

**"Sağlayıcı idempotency desteklemiyorsa?"**
O zaman zaman aşımından sonra yeniden tahsil etmek güvenli değildir. Yapılacak şey önce sağlayıcıya "bu sipariş
numarasıyla tahsilat var mı" diye sormaktır (çoğu sağlayıcı sipariş numarasıyla sorgu sunar) ve cevaba göre davranmak.
`IPaymentGateway` arayüzüne bir sorgu metodu eklemek gerekir.

**"402 yerine neden 400 ya da 422 değil?"**
400 "isteğin bozuk" der; değil. 422 de savunulabilir ve bu uç noktada zaten anahtar uyuşmazlığı için kullanılıyor;
ikisini durum koduyla ayırabilmek istemci için daha kolay. Her hata ayrıca `code` alanı taşıdığı için istemci
durum koduna bağımlı da değil.

**"İşlem sürerken gelen ikinci isteği neden bekletmiyorsun?"**
Bekletmek, açık bağlantı ve iş parçacığı tutmak demek; sağlayıcı yavaşladığında bekleyenler birikir. 409 ile hemen
dönmek istemciye kontrolü verir (kısa bir beklemeyle yeniden dener ve saklanan yanıtı alır).

**"Başarısız ödeme tutma süresini neden uzatmıyor?"**
Politika belgesindeki kural bu. Uzatsaydı, geçersiz kartla sürekli deneyen biri koltuğu süresiz kilitleyebilirdi.

**"İstemci bağlantıyı keserse ne olur?"**
Anahtar sahiplenildikten sonra isteğin `CancellationToken`'ı kullanılmaz: tahsilat ile kesinleştirme arasında yarıda
kalmak, tamamlamaktan daha kötüdür. Sağlayıcı çağrısının kendi zaman aşımı vardır (`Payments:GatewayTimeoutMilliseconds`).
İstemci yanıtı alamaz, aynı anahtarla yeniden dener ve saklanan yanıtı görür.

**"İptalde iade nasıl çift yapılmıyor?"**
İade anahtarı ödeme kimliğinden türetilir; iki eşzamanlı iptal sağlayıcıda tek iade üretir. Veritabanı tarafında
ikinci iptal `Reservation.RowVersion` çakışması alır. Sıra bilerek "önce sağlayıcı, sonra veritabanı": tersi olsaydı
ve sağlayıcı çağrısı düşseydi kullanıcıya "iade edildi" denmiş ama para gitmemiş olurdu.
(`CancellationAndRefundTests.Parallel_cancellations_of_a_paid_reservation_refund_exactly_once`.)
