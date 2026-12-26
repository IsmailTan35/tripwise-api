# Mimari

## Katmanlar ve bağımlılık yönü

```
            ┌──────────────┐
            │ TripWise.Api │  controller'lar, Program.cs, kimlik doğrulama, OpenAPI
            └──────┬───────┘
     ┌─────────────┼──────────────────┐
     ▼             ▼                  ▼
┌──────────────┐ ┌───────────┐ ┌────────────────────────┐
│ TripWise.AI  │ │           │ │ TripWise.Infrastructure│  EF Core, Identity, Redis, seed
└──────┬───────┘ │           │ └───────────┬────────────┘
       └────────►│Application│◄────────────┘
                 │           │  servisler, DTO'lar, doğrulayıcılar, arayüzler
                 └─────┬─────┘
                       ▼
                 ┌───────────┐
                 │  Domain   │  varlıklar ve alan kuralları
                 └───────────┘
```

Oklar "başvurur" demektir. Kural: bağımlılıklar hep içe doğru akar.

| Katman | Başvurabilir | Başvuramaz |
|---|---|---|
| Domain | hiçbir proje, hiçbir NuGet paketi | her şey |
| Application | Domain | Infrastructure, AI, Api, ASP.NET Core, SQL Server sağlayıcısı |
| Infrastructure | Application, Domain | AI, Api |
| AI | Application, Domain | Infrastructure, Api |
| Api | hepsi | - |

Bu tablo yalnızca belge değildir: `tests/TripWise.UnitTests/Architecture/LayerDependencyTests.cs` derlenmiş
derlemelerin başvurularını okur ve kural bozulursa kırılır.

Api'nin Infrastructure'a başvurması yalnızca **birleştirme** içindir (composition root): somut sınıfları DI kabına
tanıtan installer'ları tarar. Controller'lar Infrastructure tiplerine bağlanmaz (bunu da bir test denetler).

## Bir isteğin yolu

`GET /api/stations?city=izmir&pageSize=10`

1. **Ara katmanlar** (`Api/Common/WebApplicationExtensions.cs`): istek günlüğü → hata işleyici → durum kodu sayfaları →
   CORS → kimlik doğrulama → yetkilendirme.
2. **Model bağlama:** sorgu dizgesi `StationListQuery` nesnesine bağlanır.
3. **Doğrulama** (`FluentValidationFilter`): `IValidator<StationListQuery>` kayıtlıysa çalışır; hata varsa action
   çağrılmaz, 400 `ValidationProblemDetails` döner.
4. **Controller** (`StationsController`): servisi çağırır, başka bir şey yapmaz.
5. **Servis** (`Application/Features/Stations/StationService`): `IApplicationDbContext` üzerinden LINQ sorgusu yazar;
   `AsNoTracking`, DTO'ya izdüşüm ve sayfalama.
6. **EF Core** (`Infrastructure/Persistence/TripWiseDbContext`): LINQ'i SQL'e çevirir, SQL Server'da çalıştırır.
7. **Yanıt:** `PagedResult<StationDto>` → JSON (`{ items, page, pageSize, totalCount }`).

Hata yolu: servis `Result<T>` içinde `AppError` döner → `ApiControllerBase.FromResult` hata türünü durum koduna
çevirir → `ProblemDetails` (`application/problem+json`, alanlar: `type`, `title`, `status`, `detail`, `code`, `traceId`).

| `ErrorType` | HTTP |
|---|---|
| Validation | 400 |
| Unauthorized | 401 |
| Forbidden | 403 |
| NotFound | 404 |
| Conflict | 409 |
| BusinessRule | 422 |
| Failure | 500 |

Yakalanmamış exception'lar `GlobalExceptionHandler`'a düşer: `DomainException` → 422 (alan kodu ile),
`DbUpdateConcurrencyException` → 409, diğerleri → 500 (iç ayrıntı istemciye gitmez, günlüğe yazılır).

## Paralel çalışmayı sağlayan düzenekler

- **`IServiceInstaller` taraması.** `Program.cs` dört derlemeyi tarar ve `IServiceInstaller` uygulayan her sınıfı
  çalıştırır. Yeni özellik kendi klasörüne bir installer koyar; ortak dosyaya satır eklemez, birleştirme çakışması olmaz.
- **Özellik klasörleri.** `Application/Features/<Ozellik>/`, `Api/Controllers/<Ozellik>Controller.cs`,
  `Infrastructure/<Ozellik>/`, `Domain/<Alan>/`.
- **Kendiliğinden bulunan parçalar.** Controller'lar (MVC), doğrulayıcılar (`AddValidatorsFromAssembly`), EF varlık
  yapılandırmaları (`ApplyConfigurationsFromAssembly`).
- **Tek migration.** Şema baştan eksiksiz kuruldu; paralel dallar migration üretmez (iki dalın ayrı ayrı ürettiği
  migration'lar model anlık görüntüsünde çakışır).

## Kimlik

- Kullanıcılar ASP.NET Core Identity tablolarındadır (`ApplicationUser : IdentityUser<Guid>`, isteğe bağlı `CompanyId`).
- API, `Authorization: Bearer <jwt>` başlığındaki belirteci doğrular: imza (HS256, `Jwt:SigningKey`), issuer, audience,
  süre. Talep adları `TripWiseClaimTypes` içindedir: `sub`, `email`, `role`, `company_id`.
- Politikalar (`Policies`): `Authenticated`, `AdminOnly`, `CompanyStaff`. Rol denetimi kapıdır; "hangi firmanın kaydı"
  denetimi serviste `ICurrentUser.CanManageCompany` ile yapılır.
- Servisler `HttpContext` yerine `ICurrentUser`'a bağlanır.

## Veri

- Tek `DbContext`, tek veritabanı: alan tabloları, Identity tabloları ve vektör sütunu (`KnowledgeChunks.Embedding`,
  `vector(1024)`) aynı yerde.
- Ayrıntı: [EF Core yapılandırma ve migration yaklaşımı](interview/02-ef-core-yapilandirma-ve-migration.md).

## Gözlemlenebilirlik

- **Günlük:** Serilog, konsola yapılandırılmış çıktı (konteynerde satır başına JSON), istek başına bir satır.
- **İz ve metrik:** OpenTelemetry her zaman bağlıdır (ASP.NET Core, HttpClient, çalışma zamanı, `TripWise` kaynağı).
  `OTEL_EXPORTER_OTLP_ENDPOINT` verilmedikçe hiçbir yere gönderilmez.
- **Sağlık:** `/health/live` (bağımlılıklara bakmaz), `/health/ready` (`ready` etiketli denetimler: SQL Server, Redis).

## Testler

| Tür | Ne sınar | Nasıl |
|---|---|---|
| Mimari | Katman bağımlılıkları | Derleme başvurularını yansıma (reflection) ile okur |
| Birim | Alan kuralları, doğrulayıcılar, seed tarifesi | Bellekte, bağımlılıksız |
| Entegrasyon | HTTP → controller → servis → SQL Server | `WebApplicationFactory` + Testcontainers (SQL Server 2025, Redis) |

Entegrasyon testlerinde sahte kimlik şeması yoktur: test, uygulamanın imza anahtarıyla gerçek bir JWT üretir ve
belirteç gerçek doğrulama hattından geçer. Veri sıfırlama: Respawn tabloları boşaltır, seed yeniden çalışır.
