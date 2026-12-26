# Clean Architecture katman kararları

## Sorun

Altı oturumun (kimlik, katalog, rezervasyon, arka plan işleri, RAG, asistan) aynı çözüme paralel kod yazması
gerekiyordu. İki risk vardı:

1. **Bağımlılıkların karışması.** İş kuralları veritabanı ya da HTTP ayrıntısına bağlanırsa kural değiştirmek için
   altyapıyı, altyapı değiştirmek için kuralı bilmek gerekir; test etmek için de her şeyi ayağa kaldırmak.
2. **Ortak dosyalarda çakışma.** Herkes `Program.cs`'e servis kaydı, `DbContext`'e yapılandırma eklerse her
   birleştirmede çakışma çıkar.

## Seçenekler

| Seçenek | Artı | Eksi |
|---|---|---|
| Tek proje, klasörlerle ayrım | En az tören | Kural yalnızca disiplinle korunur; derleyici yardım etmez |
| Katmanlı (UI → BLL → DAL) | Tanıdık | İş katmanı veri katmanına bağımlı kalır; yön ters |
| **Clean Architecture (seçilen)** | Bağımlılık içe akar; kural derleyici ve testle korunur | Daha çok proje, daha çok arayüz |
| Vertical slice + MediatR | Özellik başına tek dosya | MediatR ticari lisansa geçti; ek soyutlama |

## Karar

Beş proje: `Domain ← Application ← (Infrastructure, AI) ← Api`. Özellikler Application içinde dikey klasörlerde
(`Features/<Ozellik>/`) yaşar; yani katmanlar yatay, özellikler dikey.

### 1. Domain hiçbir şeye bağımlı değil

Proje dosyası boştur: ne proje ne NuGet başvurusu vardır. Varlıklar durumlarını yalnızca kendi metotlarıyla değiştirir
(`private set`): `TripSeat.Hold`, `Reservation.Confirm`. Kural ihlali `DomainException` fırlatır.

İki yerde bu karar bedel ödetti ve bilerek ödendi:

- **Kullanıcı sınıfı Domain'de değil.** `ApplicationUser`, Identity'nin `IdentityUser<Guid>` sınıfından türemek
  zorunda; Identity bir altyapı kütüphanesi. Bu yüzden sınıf `Infrastructure/Identity`'de, alan varlıkları kullanıcıyı
  yalnızca `Guid UserId` ile gösteriyor. Yabancı anahtar yine var; EF yapılandırmasında
  `HasOne<ApplicationUser>().WithMany().HasForeignKey(r => r.UserId)` ile kuruluyor.
- **Vektör türü Domain'de değil.** SQL Server'ın vektör türü `SqlVector<float>` (SqlClient paketi). Domain'de alan
  `ReadOnlyMemory<float>`; dönüşümü Infrastructure'daki bir değer dönüştürücü yapıyor.

### 2. Application EF Core'u biliyor, SQL Server'ı bilmiyor

Kitaptaki Clean Architecture, Application'ın veritabanı kütüphanesini hiç bilmemesini, her varlık için bir repository
arayüzü yazılmasını ister. Burada bilinçli bir sapma var: Application `Microsoft.EntityFrameworkCore` paketine başvurur
ve servisler `IApplicationDbContext` üzerindeki `DbSet`'lere doğrudan LINQ yazar.

Neden: `DbSet` zaten repository, `DbContext` zaten unit of work. Üstüne bir repository katmanı koymak ya
`IQueryable` sızdırır (o zaman soyutlama sahte) ya da her sorgu için yeni metot ister ve izdüşüm
(`Select` ile yalnızca gereken sütunlar), `AsNoTracking`, sayfalama gibi EF yetenekleri arayüzün arkasında kaybolur.
Sefer arama gibi sorgu ağırlıklı bir uygulamada bu pahalı.

Sınır yine de var: Application SQL Server sağlayıcısına, ASP.NET Core'a ve SqlClient'a başvurmaz (testle doğrulanır).
SQL Server'a özgü işler (vektör araması, ham SQL, stored procedure) Infrastructure'da, Application'daki bir arayüzün
arkasında yazılır.

### 3. MediatR yok, düz servisler

Her özellik bir arayüz ve bir `internal sealed` servis sınıfı. MediatR'ın sağladığı iki şey başka yoldan çözüldü:

- *Doğrulama pipeline'ı* → bir MVC süzgeci (`FluentValidationFilter`) action parametresinin doğrulayıcısını bulup
  çalıştırıyor.
- *Controller'ın inceliği* → `ApiControllerBase.FromResult` sonucu HTTP'ye çeviriyor.

Kazanç: "Go to definition" doğrudan çalışan koda gider; bir isteğin yolunu izlemek için arada sihir yok.

### 4. Hatalar değer olarak döner

Beklenen başarısızlıklar (kayıt yok, koltuk dolu) exception değil `Result<T>` + `AppError` ile döner. Hata türü
(`NotFound`, `Conflict`...) Application'da, HTTP durum koduna çevirme Api'de tek yerde (`AppErrorHttpMapping`).
Böylece Application HTTP bilmez, controller'lar durum kodu seçmez, tüm hatalar aynı `ProblemDetails` biçiminde çıkar.

TypeScript karşılığı: `type Result<T> = { ok: true; value: T } | { ok: false; error: AppError }`.

### 5. Kendiliğinden kayıt

`IServiceInstaller` arayüzü Application'da tanımlı. `Program.cs` açılışta dört derlemeyi tarar ve bu arayüzü uygulayan
her sınıfı çalıştırır. Yeni özellik kendi klasörüne bir installer koyar; `Program.cs` değişmez. Aynı fikir başka
yerlerde de var: controller'lar, FluentValidation doğrulayıcıları ve EF yapılandırmaları da taranarak bulunur.

Bedeli: kayıt sırası belirsiz olmamalı (tam tip adına göre sıralanıyor) ve installer'lar birbirinin sırasına
güvenmemeli. Ayrıca açılışta `ValidateOnBuild` açık: eksik bir kayıt ilk istekte değil açılışta patlar.

### 6. AI ayrı bir katman

AI kodu (asistan, araçlar, RAG) kendi projesinde ve Infrastructure'a başvurmuyor. Araçlar veriye, HTTP uç noktalarının
kullandığı aynı Application servisleri üzerinden erişir; modelin "arka kapıdan" veritabanına ulaşma yolu yoktur.
Guardrail'in bir kısmı böylece mimariden gelir.

## Kodda nerede

| Ne | Dosya |
|---|---|
| Boş Domain projesi | `src/TripWise.Domain/TripWise.Domain.csproj` |
| Veritabanı arayüzü | `src/TripWise.Application/Common/Persistence/IApplicationDbContext.cs` |
| Installer taraması | `src/TripWise.Application/Common/DependencyInjection/ServiceInstallerExtensions.cs` |
| Result / AppError | `src/TripWise.Application/Common/Results/` |
| Hata → HTTP | `src/TripWise.Api/Common/ApiControllerBase.cs`, `Common/Errors/` |
| Doğrulama süzgeci | `src/TripWise.Api/Common/Validation/FluentValidationFilter.cs` |
| Birleştirme noktası | `src/TripWise.Api/Program.cs` |
| Örnek özellik | `src/TripWise.Application/Features/Stations/`, `src/TripWise.Api/Controllers/StationsController.cs` |

## Hangi test kanıtlıyor

- `tests/TripWise.UnitTests/Architecture/LayerDependencyTests.cs`: Domain'in hiçbir projeye ve çerçeve kitaplığına
  başvurmadığını, Application'ın yalnızca Domain'e başvurduğunu ve ASP.NET/SQL Server bilmediğini, AI'ın
  Infrastructure'a başvurmadığını, controller'ların Infrastructure tiplerine bağlanmadığını doğrular. Derlenmiş
  derlemelerin başvuru listesini okur; biri yanlış bir `using` ekleyip o tipi kullanırsa kırılır.
- `tests/TripWise.UnitTests/Application/ServiceInstallerScanTests.cs`: taramanın, adı hiçbir yerde geçmeyen
  installer'ı bulduğunu doğrular.
- `tests/TripWise.IntegrationTests/Platform/ErrorHandlingTests.cs`: `Result` hatasının, `DomainException`'ın ve
  beklenmeyen exception'ın doğru durum koduyla ve iç ayrıntı sızdırmadan `ProblemDetails`'e çevrildiğini doğrular.

## Mülakatta sorulabilecekler

- **"Application'ın EF Core'a başvurması Clean Architecture'ı bozmuyor mu?"** Katı tanımı bozuyor; bilinçli bir takas.
  Korunan şey bağımlılığın yönü ve değiştirilebilirlik sınırı: sağlayıcı (SQL Server) ve çerçeve (ASP.NET) dışarıda.
  ORM'i değiştirmek zaten repository arkasında da ucuz olmazdı.
- **"Neden repository yok, nasıl test ediyorsunuz?"** Sorgu mantığı gerçek veritabanına karşı entegrasyon testiyle
  sınanıyor (Testcontainers). Bellek içi sahte sağlayıcı, çeviri hatalarını ve SQL Server'a özgü davranışı
  (collation, rowversion, vector) yakalayamaz.
- **"Installer taramasının maliyeti?"** Açılışta bir kez yansıma; isteklerde maliyeti yok.
