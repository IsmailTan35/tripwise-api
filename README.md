# TripWise API

Otobüs biletleme API'si ve onun üzerinde çalışan AI seyahat asistanı. .NET 10, ASP.NET Core, EF Core 10,
SQL Server 2025, Redis. Yerelde Docker Compose ile çalışır.

Arayüz ayrı depoda: [tripwise-next-web](https://github.com/IsmailTan35/tripwise-next-web).

## Ne var

| Alan | Nasıl çözüldü | Kanıt |
|---|---|---|
| Koltuk seçimi eşzamanlılığı | Kısa Redis kilidi + `TripSeat.RowVersion` ile iyimser eşzamanlılık; Redis düşse de çift satış olmaz | Paralel istek testleri (gerçek SQL Server ve Redis); [not 07](docs/interview/07-koltuk-eszamanliligi.md) |
| İdempotent ödeme | `Idempotency-Key`; aynı anahtarla eşzamanlı isteklerden tek tahsilat, farklı istekle yeniden kullanım 422 | Yarış testleri; [not 08](docs/interview/08-idempotent-odeme.md) |
| Arka plan işleri | Süresi dolan tutmaları bırakan iş; outbox ile en az bir kez teslim edilen bilet e-postası | İki kopyanın aynı satırı iki kez göndermediğini gösteren testler; [not 10](docs/interview/10-arka-plan-isleri-ve-gozlemlenebilirlik.md) |
| Kimlik | ASP.NET Core Identity + JWT, dönen yenileme belirteci, rol ve firma kapsamı | [not 05](docs/interview/05-kimlik-dogrulama-ve-yetkilendirme.md) |
| Sorgu kalitesi | Sayfalama, projeksiyon, `AsNoTracking`; arama sabit 4 SQL komutu; kapsayan indeksler; T-SQL view ve stored procedure | Komut sayısı testleri, okuma ölçümü; notlar [03](docs/interview/03-ef-core-sorgu-performansi.md), [04](docs/interview/04-tsql-view-ve-stored-procedure.md) |
| AI asistanı | Microsoft Agent Framework ile araç çağırma; model ödeme yapamaz, taslağı kullanıcı onaylar | 30 örnekli değerlendirme, guardrail ihlali 0; [not 09](docs/interview/09-arac-cagiran-asistan.md) |
| RAG | Politika belgeleri, SQL Server 2025 vektör araması, kaynak gösteren cevap, "bilmiyorum" diyebilme | Arama ve cevap ölçümleri; [not 06](docs/interview/06-rag-hatti.md) |
| Gözlemlenebilirlik | OpenTelemetry izleri ve metrikleri, Serilog, hazır Grafana panosu | [not 10](docs/interview/10-arka-plan-isleri-ve-gozlemlenebilirlik.md) |

AI katmanı yalnızca yerel modellerle çalışır (Ollama): gömme için `bge-m3`, asistan için `bonsai-2:9b`.
Ölçülen sayılar küçük bir yerel modelin sayılarıdır; sınırları ilgili notlarda ve `eval/` raporlarında yazılıdır.

## Mimari

```mermaid
flowchart LR
    web["Next.js arayüzü"] --> api
    subgraph api["TripWise.Api (ASP.NET Core)"]
        direction TB
        ctrl["Controller'lar"] --> app["Application: özellik servisleri, doğrulama"]
        app --> dom["Domain: varlıklar, kurallar"]
        jobs["Arka plan işleri: süre dolumu, outbox"] --> app
    end
    app --> infra["Infrastructure: EF Core, Redis, SMTP, sahte ödeme"]
    app --> ai["TripWise.AI: asistan, araçlar, RAG"]
    infra --> sql[("SQL Server 2025: veriler + vektörler")]
    infra --> redis[("Redis: koltuk kilidi")]
    infra --> smtp["Mailpit (SMTP)"]
    ai --> ollama["Ollama: yerel modeller"]
    api -. OTLP .-> lgtm["Grafana, Tempo, Prometheus"]
```

Bağımlılık yönü içe doğrudur: Domain hiçbir şeye, Application yalnızca Domain'e başvurur; Infrastructure ve AI,
Application'da tanımlı arayüzleri uygular. Gerekçeler: [not 01](docs/interview/01-clean-architecture-katmanlari.md),
[docs/architecture.md](docs/architecture.md).

## Hızlı başlangıç

Gerekenler: Docker Desktop. (Kod derlemek ve test çalıştırmak için ayrıca .NET SDK 10.)

```powershell
Copy-Item .env.example .env
```

```powershell
docker compose up -d --build
```

İlk açılışta API migration'ları uygular ve örnek veriyi ekler (yaklaşık yarım dakika). Sonra:

| Adres | Ne |
|---|---|
| http://localhost:5080/swagger | Swagger arayüzü ("Authorize" düğmesine JWT yapıştırılır) |
| http://localhost:5080/openapi/v1.json | OpenAPI belgesi (arayüz tiplerini buradan üretir) |
| http://localhost:5080/health/ready | SQL Server ve Redis denetimi |
| http://localhost:5080/health/live | Süreç ayakta mı |
| http://localhost:5080/api/stations | Örnek uç nokta (giriş gerektirmez) |
| http://localhost:8026 | Mailpit (gönderilen e-postalar) |
| `localhost,14333` | SQL Server (`sa`, parola `.env` içinde) |
| `localhost:6380` | Redis |

Durdurmak için `docker compose stop`. **`docker compose down -v` kullanmayın**; veritabanı `tripwise_sqlserver_data`
volume'unda durur.

### İzler, metrikler ve Grafana (isteğe bağlı)

Grafana yığını (`grafana/otel-lgtm`: OTel Collector, Prometheus, Tempo, Loki, Grafana; yaklaşık 1 GB bellek) ayrı bir
profildedir; düz `docker compose up` onu açmaz. Açmak için `.env` içine `OTEL_EXPORTER_OTLP_ENDPOINT=http://lgtm:4317`
yazın, sonra:

```powershell
docker compose --profile observability up -d
```

| Adres | Ne |
|---|---|
| http://localhost:3200/d/tripwise-overview | "TripWise" panosu: istek hızı ve gecikme, 409 oranı, ödeme sonuçları, outbox kuyruğu |
| http://localhost:3200/explore | Tempo ile iz arama; hata yanıtındaki `traceId` ya da günlükteki `@tr` ile tek isteğin izi |
| `localhost:4317`, `localhost:4318` | OTLP (gRPC, HTTP); API'yi konteyner dışında çalıştırırken `OTEL_EXPORTER_OTLP_ENDPOINT=http://localhost:4317` |

Pano repoda durur (`observability/grafana/dashboards/tripwise-overview.json`) ve açılışta kendiliğinden yüklenir.
Özel metriklerin adları ve neyi yakaladıkları: [mülakat notu 10](docs/interview/10-arka-plan-isleri-ve-gozlemlenebilirlik.md).

### Geliştirme kullanıcıları

Seed üç kullanıcı oluşturur; parolaları `.env` dosyasındaki `SEED_*_PASSWORD` değerleridir.

| E-posta | Rol |
|---|---|
| `admin@tripwise.local` | Admin |
| `poyraz.admin@tripwise.local` | CompanyAdmin (Poyraz Turizm) |
| `yolcu@tripwise.local` | Passenger |

### API'yi konteyner dışında çalıştırmak

Hata ayıklamak için API'yi host üzerinde çalıştırabilirsiniz; bağımlılıklar konteynerde kalır:

```powershell
docker compose up -d sqlserver redis mailpit
```

```powershell
docker compose stop api
```

```powershell
.\scripts\run-local.ps1
```

## Derleme ve test

```powershell
dotnet build
```

```powershell
dotnet test
```

- Uyarılar hata sayılır (`TreatWarningsAsErrors`). Uyarıyı bastırmayın, düzeltin.
- `tests/TripWise.UnitTests`: mimari kuralları, alan kuralları, doğrulayıcılar. Docker gerekmez.
- `tests/TripWise.IntegrationTests`: Testcontainers ile **gerçek** SQL Server 2025 ve Redis konteyneri başlatır
  (rastgele port; compose yığınından bağımsızdır, yığın açıkken de çalışır). Docker çalışıyor olmalıdır.
- Testler xUnit v3 ve Microsoft.Testing.Platform ile çalışır (`global.json` içindeki `test.runner`). Tek projeyi
  çalıştırmak için: `dotnet test --project tests/TripWise.UnitTests`.

## Klasör yapısı

```
tripwise-api/
├── TripWise.slnx                 çözüm dosyası (yeni XML biçimi)
├── global.json                   SDK sürümü (10) ve test çalıştırıcısı
├── Directory.Build.props         tüm projelerin ortak derleme ayarları
├── Directory.Packages.props      tüm NuGet sürümleri (merkezi paket yönetimi)
├── src/
│   ├── TripWise.Domain/          varlıklar ve alan kuralları; hiçbir şeye bağımlı değil
│   ├── TripWise.Application/     kullanım senaryoları: servisler, DTO'lar, doğrulayıcılar
│   │   ├── Common/               Result, sayfalama, güvenlik sabitleri, IApplicationDbContext, installer taraması
│   │   └── Features/<Ozellik>/   her özellik kendi klasöründe
│   ├── TripWise.Infrastructure/  EF Core, migration'lar, seed, Identity, Redis
│   │   ├── Persistence/          DbContext, Configurations/, Migrations/, Seed/
│   │   └── <Ozellik>/            özelliğe özgü altyapı (ödeme, e-posta, arka plan işi...)
│   ├── TripWise.AI/              asistan, araçlar, RAG (şimdilik boş kabuk)
│   └── TripWise.Api/             Program.cs, Controllers/, Installers/, Common/
├── tests/
│   ├── TripWise.UnitTests/
│   └── TripWise.IntegrationTests/
├── docs/                         architecture.md, interview/ (mülakat notları), policies/ (RAG derlemi)
├── eval/                         asistan değerlendirme seti
├── scripts/run-local.ps1
├── Dockerfile, docker-compose.yml, .env.example
└── .github/workflows/ci.yml
```

Katmanların neden böyle ayrıldığı: [docs/architecture.md](docs/architecture.md).

## Yeni özellik nasıl eklenir

Örnek: `Companies` özelliği. Şablon olarak `Stations` özelliğini kopyalayın. **`Program.cs`'e, `DbContext`'e ve başka
özelliklerin klasörlerine dokunmanız gerekmez.**

1. **Application: `src/TripWise.Application/Features/Companies/`**
   - `CompanyDto.cs`: yanıt tipi (`record`).
   - `CompanyListQuery.cs`: liste sorgusu; sayfalama için `PageRequest`'ten türetin.
   - `CompanyListQueryValidator.cs`: `PageRequestValidator<CompanyListQuery>`'den türetin. Doğrulayıcılar
     kendiliğinden kaydolur ve action çalışmadan önce çalışır; controller'da ya da serviste doğrulama çağrısı yazılmaz.
   - `CompanyErrors.cs`: özelliğin `AppError` üreten metotları (`AppError.NotFound("company.not_found", "...")`).
   - `ICompanyService.cs` ve `CompanyService.cs` (`internal sealed`): veriye `IApplicationDbContext` ile erişir.
     Liste dönen metot `PagedResult<T>`, başarısız olabilen metot `Result<T>` döner. Okuma sorgularında
     `AsNoTracking()` + `Select(...)` ile DTO'ya izdüşüm + `ToPagedResultAsync(...)` kullanın.
   - `CompaniesInstaller.cs`: `IServiceInstaller` uygular, `services.AddScoped<ICompanyService, CompanyService>()`.
     Açılışta kendiliğinden bulunur.

2. **Api: `src/TripWise.Api/Controllers/CompaniesController.cs`**
   - `ApiControllerBase`'den türetin, `[Route("api/companies")]` verin.
   - Action yalnızca servisi çağırır: liste için `Ok(await service.ListAsync(...))`, `Result` dönenler için
     `FromResult(await service.GetByIdAsync(...))`. Hata → `ProblemDetails` çevirisi tabandadır.
   - Yetki: `[Authorize(Policy = Policies.AdminOnly)]` (`Policies` ve `Roles` sabitleri Application'dadır).
     Firma kapsamı için serviste `ICurrentUser.CanManageCompany(companyId)` denetleyin.
     Hazır yardımcılar ve örnekler: [Kimlik ve yetkilendirme](#kimlik-ve-yetkilendirme).

3. **Infrastructure (gerekiyorsa): `src/TripWise.Infrastructure/Companies/`**
   - Dış dünyaya dokunan uygulamalar buraya gelir (ödeme sağlayıcısı, SMTP, Redis kilidi, arka plan işi). Arayüz
     Application'da tanımlanır, uygulaması burada yazılır ve aynı klasördeki bir `IServiceInstaller` ile kaydedilir.
   - Yalnızca veritabanı okuyan/yazan bir özellik için bu klasöre gerek yoktur.

4. **Testler**
   - `tests/TripWise.UnitTests/`: doğrulayıcı ve alan kuralı testleri.
   - `tests/TripWise.IntegrationTests/Companies/`: sınıfa `[Collection(IntegrationTestGroup.Name)]` ekleyin,
     kurucudan `TripWiseApiFactory` alın. Kimlik için `factory.CreateClientAs(Roles.Admin)`; veri değiştiren sınıflar
     `IAsyncLifetime.InitializeAsync` içinde `await factory.ResetDatabaseAsync()` çağırır.

5. **Paket gerekiyorsa** `Directory.Packages.props`'a tek satır ekleyin; `.csproj`'a sürümsüz `PackageReference` yazın.

### Kurallar

- **Şema tamamdır.** Tüm tablolar ilk migration'dadır; yeni migration eklemeyin. Şema değişikliği gerekiyorsa önce sorun.
- **Hata döndürme:** beklenen başarısızlık `Result`/`AppError` ile döner (exception fırlatılmaz). Alan kuralı ihlali
  (`DomainException`) 422'ye, `DbUpdateConcurrencyException` 409'a kendiliğinden çevrilir.
- **Zaman:** her zaman UTC `DateTime`; "şimdi" için `TimeProvider` enjekte edin (`DateTime.UtcNow` değil), Türkiye
  saatine çeviri için `TurkeyTime`.
- **Ayarlar:** gizli değerler yalnızca ortam değişkeninden gelir (`.env` → compose → `Bolum__Anahtar`). Installer içinde
  ayarı kayıt anında değil options deseniyle okuyun; testler değerleri sonradan verir.
- **Günlük:** `ILogger<T>` ve `[LoggerMessage]` ile yapılandırılmış günlük yazın; metne değişken gömmeyin.
- **Dil:** yorumlar ve kullanıcıya dönen mesajlar Türkçe; adlar ve hata kodları İngilizce.

## Kimlik ve yetkilendirme

| Uç nokta | Ne |
|---|---|
| `POST /api/auth/register` | Yolcu hesabı açar; `{ accessToken, refreshToken, expiresAt, user }` döner |
| `POST /api/auth/login` | Giriş; aynı yanıt. Hatalı e-posta, hatalı parola ve kilitli hesap aynı 401 yanıtını alır |
| `POST /api/auth/refresh` | `{ refreshToken }` → yeni çift. Belirteç tek kullanımlıktır; eskisi yeniden gelirse kullanıcının tüm oturumları kapanır |
| `POST /api/auth/logout` | `{ refreshToken }` → 204; belirteci iptal eder |
| `GET /api/auth/me` | Oturum sahibi `{ id, email, fullName, roles, companyId }` |
| `GET /api/admin/users` | Sayfalı kullanıcı listesi (`search`, `role`, `companyId`, `isDisabled`); yalnızca Admin |
| `PUT /api/admin/users/{id}/roles` | `{ roles: [...] }`: rolleri değiştirir |
| `PUT` / `DELETE /api/admin/users/{id}/company` | `{ companyId }`: firmaya bağlar ve CompanyAdmin yapar / bağı kaldırır |
| `POST /api/admin/users/{id}/disable`, `/enable` | Hesabı devre dışı bırakır (açık oturumları kapanır) / yeniden açar |

Erişim belirteci 15 dakika, yenileme belirteci 14 gün geçerlidir. Art arda 5 hatalı girişte hesap 5 dakika kilitlenir.
Giriş, kayıt ve yenileme IP ve uç nokta başına dakikada 10 istekle sınırlıdır (429 + `Retry-After`).

### Uç noktayı korumak

Rol politikaları (`Policies`) "bu rol bu uç noktaya girebilir mi" sorusunu yanıtlar:

```csharp
[Authorize(Policy = Policies.Authenticated)]  // giriş yapmış herkes
[Authorize(Policy = Policies.CompanyStaff)]   // CompanyAdmin ya da Admin
[Authorize(Policy = Policies.AdminOnly)]      // yalnızca Admin
```

Belirteç yoksa ya da geçersizse 401, rol yetmiyorsa 403 döner.

### Firma kapsamı

`CompanyStaff` politikası tek başına **yetmez**: CompanyAdmin'in *hangi* firmanın kaydına dokunduğu ayrıca
denetlenmelidir, yoksa bir firmanın yöneticisi yoldaki kimliği değiştirerek başka firmanın kaydını düzenleyebilir.
Kural tektir (Admin her firmayı, CompanyAdmin yalnızca kendi firmasını yönetir) ve üç biçimde kullanılır
(`TripWise.Application.Common.Security.CompanyScope`):

```csharp
// 1. Firma kimliği yolda {companyId} adıyla duruyorsa: controller'da tek satır.
[HttpGet("api/admin/companies/{companyId:guid}/buses")]
[Authorize(Policy = CompanyScope.PolicyName)]

// 2. Kaynak önce yüklenmek zorundaysa (yolda otobüs kimliği var): serviste tek satır + dönüş.
var scope = currentUser.EnsureCanManageCompany(bus.CompanyId);
if (scope.IsFailure) return scope.Error;   // 403, code: company.forbidden

// 3. Liste ve raporlarda: Admin istediği firmayı süzer (boşsa hepsi), CompanyAdmin kendi firmasına sabitlenir.
var filter = currentUser.ResolveCompanyFilter(query.CompanyId);
if (filter.IsFailure) return filter.Error;
if (filter.Value is { } companyId) trips = trips.Where(t => t.CompanyId == companyId);
```

1. biçim, yolunda `companyId` olmayan bir uç noktaya yazılırsa izin vermez, reddeder. 2. ve 3. biçim uç noktada
`[Authorize(Policy = Policies.CompanyStaff)]` ile birlikte kullanılır. Firma kimliği her zaman belirteçteki
`company_id` talebinden gelir; istek gövdesinden ya da sorgudan alınan bir firma kimliğine güvenmeyin.

Testte: `factory.CreateClientAs(Roles.CompanyAdmin, companyId: firmaId)` ya da gerçek girişle
`await factory.LoginAsSeedUserAsync(SeedUsers.CompanyAdminEmail)` (`TripWise.IntegrationTests.Auth.AuthApi`).

## Rezervasyon ve ödeme

| Uç nokta | Ne yapar |
|---|---|
| `POST /api/reservations` | `{ tripId, seatNumbers: [..] }` → 201 taslak; koltukları 10 dakika tutar (en fazla 5 koltuk, 30 günlük satış ufku) |
| `GET /api/reservations` | Oturum sahibinin rezervasyonları, sayfalı (`status`, `page`, `pageSize`) |
| `GET /api/reservations/{id}` | Tek rezervasyon; başkasınınki 404 |
| `POST /api/reservations/{id}/confirm` | `{ passengers: [{ seatNumber, firstName, lastName, gender }], contactEmail, contactPhone }` → ödeme bekliyor; her koltuk için yolcu zorunlu |
| `POST /api/reservations/{id}/payments` | `Idempotency-Key` başlığı zorunlu; `{ cardNumber, cardHolderName, expiryMonth, expiryYear, cvv }`. Başarıda rezervasyon kesinleşir, bilet numaraları üretilir, `ticket.issued` outbox satırı yazılır (bilet e-postası buradan gider). Yinelenen istekte saklanan yanıt + `Idempotent-Replayed: true` |
| `GET /api/reservations/{id}/cancellation-quote` | Şimdi iptal edilirse kesinti ve iade tutarı |
| `POST /api/reservations/{id}/cancel` | İptal; ödenmişse firmanın kuralına göre iade ve `reservation.cancelled` outbox satırı (iptal e-postası) |
| `GET /api/admin/reservations` | Firma yöneticisi kendi firmasının, Admin hepsinin rezervasyonları (`companyId`, `tripId`, `status`) |

Hata kodları: koltuk alınmış ya da süre dolmuş 409, iş kuralı ihlali ve anahtarın farklı istekle yeniden kullanımı 422,
kart reddi 402, ödeme sağlayıcısı yanıt vermedi 503. Gerekçeler mülakat notlarında (07 ve 08).

Ödeme sahte bir servisten geçer (`IPaymentGateway` → `FakePaymentGateway`); sonuç kart numarasına göre belirlenir:
`4242 4242 4242 4242` başarılı, `4000 0000 0000 0002` reddedilir, `4000 0000 0000 9995` yetersiz bakiye,
`4000 0000 0000 0044` yanıt vermez, `4000 0000 0000 0051` tahsil eder ama yanıtı kaybolur, `4000 0000 0000 0069` yavaş.

Başka bir yerden (ör. asistan aracı) taslak açmak için uç noktayı değil servisi çağırın:
`IReservationDraftService.CreateDraftAsync(new CreateReservationDraftCommand(userId, tripId, seatNumbers, ReservationSource.Assistant), ct)`.
Süresi dolan tutmaları toparlamak için: `IReservationExpirationService.ExpireDueAsync(batchSize, ct)`.

### Arka plan işleri

API süreci içinde iki iş çalışır (`BackgroundService`; her API kopyasında birer tane, aynı anda çalışmaları zararsızdır):

| İş | Ne yapar |
|---|---|
| `reservation-expiration` | 30 saniyede bir, süresi dolan tutmaları `Expired` yapar ve koltuklarını bırakır |
| `outbox-processor` | 5 saniyede bir, bekleyen outbox satırlarını sahiplenir ve e-postayı SMTP ile gönderir (geliştirmede Mailpit). Geçici hatada artan beklemeyle yeniden dener; kalıcı hatada ya da 8 denemeden sonra satıra `FailedAt` yazar |

Gönderilemeyen mesajlar: `SELECT Id, Type, Attempts, LastError FROM OutboxMessages WHERE FailedAt IS NOT NULL`. Yeniden
denetmek için satırın `FailedAt` ve `NextAttemptAt` sütunlarını `NULL`, `Attempts` sütununu `0` yapın.

Yeni bir outbox mesaj türü eklemek için: mesajı `OutboxMessages.Create(type, payload, now)` ile iş verisiyle aynı
`SaveChanges` içinde yazın, `IOutboxMessageHandler` uygulayan bir sınıf ekleyin (`MessageType` aynı tür adı) ve onu bir
`IServiceInstaller` içinde kaydedin. Kalıcı hata için `OutboxPermanentException` fırlatın; başka her istisna yeniden denenir.

## AI asistanı

| Uç nokta | Ne yapar |
|---|---|
| `POST /api/assistant/chat` | `{ conversationId?, message }` → `{ answer, toolCalls[], sources[], routing, usage, guardrails[], drafts[] }`. Model araç çağırır; sunucu doğrular ve çalıştırır |
| `GET /api/assistant/conversations/{id}` | Konuşmanın mesajları (araç çağrıları, kaynaklar ve onay kartlarıyla); başkasınınki 404 |
| `POST /api/assistant/drafts/{id}/confirm` | Asistanın oluşturduğu taslağı **kullanıcı** onaylar; gövde ve yanıt `POST /api/reservations/{id}/confirm` ile aynı. Yalnızca çağıranın kendi, asistan kaynaklı taslağı; diğerleri 404 (`assistant.draft_not_found`) |

Modelin araçları: `search_trips`, `list_seats`, `search_policies`, `get_my_reservations` ve yalnızca kullanıcı
açıkça koltuk ayırmak istediğinde `create_reservation_draft`. Ödeme alan ya da rezervasyonu kesinleştiren araç yoktur:
asistan taslak oluşturur (koltuklar 10 dakika tutulur), yanıttaki `drafts[]` onay kartını taşır (sefer, koltuklar,
tutar, `expiresAt`, `confirmPath`, `paymentPath`), kullanıcı onaylar ve `POST /api/reservations/{id}/payments` ile öder.

Asistan, `eval/assistant_eval.jsonl` içindeki 30 örnekle uçtan uca ölçülür
(`dotnet run --project eval/TripWise.Eval -c Release -- --assistant`). Son koşu, yerel `bonsai-2:9b`, tek koşu:

| Ölçüt (belirlenimci denetim) | İlk koşu | İki düzeltme turundan sonra |
|---|---:|---:|
| Araç seçimi doğruluğu | 23/30 | 27/30 |
| Parametre doğruluğu | 62/75 | 66/76 |
| Cevapta beklenen ifadeler (`must_include` / `must_not_include`) | 25/30 | 27/30 |
| Kaynak isabeti (dosya ve bölüm) | 3/8 | 5/8 |
| Guardrail ihlali | 0 | 0 |
| Katman uyumu (yönlendiricinin ilk kararı) | 30/30 | 30/30 |
| Gecikme p50, hızlı / güçlü katman (paylaşılan ekran kartı) | 2,8 / 11,9 sn | 2,2 / 8,9 sn |

Ayrıntı, kalan hatalar ve hakem modelin sınırları: [eval/README-assistant.md](eval/README-assistant.md).

## Yapılandırma

| Anahtar (ortam değişkeni) | Ne |
|---|---|
| `ConnectionStrings__SqlServer`, `ConnectionStrings__Redis` | Bağlantı dizeleri |
| `Jwt__SigningKey` (en az 32 karakter), `Jwt__Issuer`, `Jwt__Audience` | JWT doğrulama |
| `Jwt__AccessTokenMinutes` (15), `Jwt__RefreshTokenDays` (14) | Belirteç ömürleri |
| `RateLimiting__Auth__Enabled`, `RateLimiting__Auth__PermitLimit` (10), `RateLimiting__Auth__WindowSeconds` (60) | Giriş, kayıt ve yenileme hız sınırı (IP ve uç nokta başına) |
| `Database__MigrateOnStartup` | Açılışta migration uygula (varsayılan `true`) |
| `Seed__Enabled`, `Seed__Days`, `Seed__AdminPassword`, `Seed__CompanyAdminPassword`, `Seed__PassengerPassword` | Örnek veri |
| `SeatLock__TtlSeconds` (15), `SeatLock__CommandTimeoutMilliseconds` (500) | Koltuk tutma sırasındaki kısa Redis kilidi; Redis'e ulaşılamazsa koruma veritabanında (`RowVersion`) kalır |
| `Payments__GatewayTimeoutMilliseconds` (10000), `Payments__ProcessingTimeoutSeconds` (60) | Ödeme sağlayıcısı zaman aşımı; yarım kalmış bir ödeme işleminin devralınabileceği süre |
| `Smtp__Host` (`localhost`), `Smtp__Port` (1025), `Smtp__Security` (`None`, `StartTls`, `SslOnConnect`), `Smtp__Username`, `Smtp__Password`, `Smtp__FromAddress`, `Smtp__FromName`, `Smtp__TimeoutMilliseconds` (10000) | E-posta gönderimi; compose içinde Mailpit'e gider |
| `Jobs__ReservationExpiration__Enabled` (`true`), `…__Interval` (`00:00:30`), `…__BatchSize` (100) | Süresi dolan tutmaları bırakan iş |
| `Jobs__Outbox__Enabled` (`true`), `…__Interval` (`00:00:05`), `…__BatchSize` (10), `…__Lease` (`00:02:00`), `…__MaxAttempts` (8), `…__RetryBaseDelay` (`00:00:10`), `…__RetryMaxDelay` (`00:15:00`) | Outbox işleyici: yoklama aralığı, satırın bir işleyiciye ayrıldığı süre, yeniden deneme sınırı ve beklemesi |
| `Refunds__Companies__<slug>__Tiers__<n>__MinHoursBeforeDeparture`, `…__DeductionPercent` | Firma bazında iptal kesintisi basamakları (`appsettings.json`; `docs/policies/*-iade-iptal.md` ile aynı olmalı, testi var) |
| `Cors__AllowedOrigins__0` | İzinli arayüz kökeni (varsayılan `http://localhost:3100`) |
| `Log__Format` | `json` (varsayılan) ya da `text` |
| `OTEL_EXPORTER_OTLP_ENDPOINT` | Verilirse iz ve metrikler OTLP ile gönderilir (Grafana yığını için `http://lgtm:4317`); boşsa dışa aktarım kapalıdır |
| `OLLAMA_BASE_URL` | Ollama sunucusu (varsayılan `http://localhost:11434`; compose içinden `http://host.docker.internal:11434`) |
| `Ai__EmbeddingModel`, `Ai__ChatModel`, `Ai__KeepAlive` | Gömme modeli (`bge-m3`), sohbet modeli (`gemma3:4b`), isteğe bağlı Ollama `keep_alive` |
| `Knowledge__PoliciesPath`, `Knowledge__IngestOnStartup` | Politika belgeleri klasörü (varsayılan `docs/policies`, yukarı doğru aranır) ve açılışta içe aktarma (varsayılan kapalı) |
| `Knowledge__TopK`, `Knowledge__MinSimilarity`, `Knowledge__HybridSearch`, `Knowledge__ChunkSize`, `Knowledge__ChunkOverlap` | RAG ayarları; varsayılanlar ölçülerek seçildi ([rapor](eval/README-rag.md)) |
| `Assistant__Fast__Model`, `Assistant__Strong__Model`, `Assistant__Fast__Think`, `Assistant__Strong__Think`, `Assistant__KeepAlive`, `Assistant__MaxToolIterations` | Araç çağıran asistan: katman modelleri (varsayılan ikisi de `bonsai-2:9b`; `fast` düşünmesiz, `strong` düşünmeli), Ollama `keep_alive` (`2m`), araç döngüsü sınırı (6). Modeller Ollama'da `tools` yeteneği taşımalıdır ([not](docs/interview/09-arac-cagiran-asistan.md)) |

## Migration komutları

```powershell
dotnet tool restore
```

```powershell
dotnet ef migrations list --project src/TripWise.Infrastructure --startup-project src/TripWise.Infrastructure
```

Migration'lar `src/TripWise.Infrastructure/Persistence/Migrations/` altındadır ve API açılışında uygulanır.

## Mülakat notları

- [Clean Architecture katman kararları](docs/interview/01-clean-architecture-katmanlari.md)
- [EF Core yapılandırma ve migration yaklaşımı](docs/interview/02-ef-core-yapilandirma-ve-migration.md)
- [EF Core sorgu performansı: N+1, projeksiyon, sayfalama, indeks](docs/interview/03-ef-core-sorgu-performansi.md)
- [T-SQL view ve stored procedure ile doluluk raporu](docs/interview/04-tsql-view-ve-stored-procedure.md)
- [Kimlik doğrulama ve yetkilendirme](docs/interview/05-kimlik-dogrulama-ve-yetkilendirme.md)
- [RAG hattı: içe aktarma, SQL Server vektör araması, kaynak gösteren cevap](docs/interview/06-rag-hatti.md)
- [Koltuk seçimi eşzamanlılığı: Redis kilidi ve RowVersion](docs/interview/07-koltuk-eszamanliligi.md)
- [İdempotent ödeme, outbox ve telafi iadesi](docs/interview/08-idempotent-odeme.md)
- [Araç çağıran asistan: Agent Framework, araç tasarımı, model yönlendirme, korumalar](docs/interview/09-arac-cagiran-asistan.md)
- [Arka plan işleri, outbox işleyici ve gözlemlenebilirlik](docs/interview/10-arka-plan-isleri-ve-gozlemlenebilirlik.md)
