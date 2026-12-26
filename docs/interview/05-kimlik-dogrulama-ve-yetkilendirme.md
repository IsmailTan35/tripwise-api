# Kimlik doğrulama ve yetkilendirme

## Sorun

API durumsuz (stateless) olmalı: her istek kim olduğunu kendisi taşımalı, sunucu bellekte oturum tutmamalı. Aynı
anda şunlar da gerekiyor:

1. Çalınan bir belirtecin verebileceği zarar sınırlı olmalı.
2. Kullanıcı her 15 dakikada bir parola girmemeli.
3. Bir oturum istenildiği an kapatılabilmeli (çıkış, hesabı kapatma, hırsızlık şüphesi).
4. "Bu rol bu uç noktaya girebilir mi" ile "bu kullanıcı **bu firmanın** kaydına dokunabilir mi" ayrı sorulardır;
   ikisi de yanıtlanmalı.

## Neden iki belirteç

Tek bir JWT ile 1. ve 2. madde birbirine zıttır: ömür kısaysa kullanıcı sürekli giriş yapar, uzunsa çalınan belirteç
uzun süre geçerlidir. JWT imzayla doğrulanır, veritabanına bakılmaz; bu onu hızlı yapar ama **geri alınamaz** kılar.

| | Erişim belirteci | Yenileme belirteci |
|---|---|---|
| Biçim | JWT (HS256), içinde `sub`, `email`, `name`, `role`, `company_id` | Anlamsız rastgele dizge (256 bit) |
| Ömür | 15 dakika (`Jwt:AccessTokenMinutes`) | 14 gün (`Jwt:RefreshTokenDays`) |
| Nereye gider | Her isteğe (`Authorization: Bearer`) | Yalnızca `/api/auth/refresh` ve `/api/auth/logout` |
| Doğrulama | İmza + süre; veritabanı yok | Her seferinde veritabanı |
| İptal | Edilemez; süresi dolana kadar geçerli | Anında |

Böylece sık giden belirteç kısa ömürlü ve hızlı, uzun ömürlü belirteç seyrek gider ve iptal edilebilir. Bedeli:
hesabı kapatılan kullanıcının elindeki erişim belirteci en çok 15 dakika daha çalışır. Bunu sıfırlamanın yolu her
istekte veritabanına ya da Redis'teki bir kara listeye bakmaktır; o zaman JWT'nin "veritabanına bakmama" kazancı
gider. Burada 15 dakika kabul edildi; `GET /api/auth/me` ve yenileme ise veritabanına bakar ve hemen reddeder.

## Döndürme (rotation) ve yeniden kullanımın saptanması (reuse detection)

**Rotation:** yenileme belirteci tek kullanımlıktır. `/api/auth/refresh` eskisini iptal eder, yenisini verir ve
eskisine "yerine şu geçti" diye yazar (`ReplacedByTokenId`). Çalınan bir belirtecin değeri böylece bir sonraki
yenilemeye kadar sürer.

**Reuse detection:** rotation tek başına yetmez; saldırgan belirteci meşru kullanıcıdan *önce* kullanırsa yeni çifti
o alır. Ama bu durumda aynı belirteç iki kez gelmiş olur ve sunucu bunu görebilir:

```
Giriş            → R1
Saldırgan R1'i kopyalar
Kullanıcı  R1 →  R2   (R1: iptal, yerine R2)
Saldırgan  R1 →  401  ve kullanıcının TÜM belirteçleri iptal (R2 dahil)
Kullanıcı  R2 →  401  → yeniden giriş yapar; saldırganın elinde geçerli hiçbir şey kalmaz
```

Hangisinin saldırgan olduğu bilinemez (sıra tersi de olabilir), bu yüzden ikisi de dışarı atılır. Kullanıcı için
bedeli bir kez daha giriş yapmaktır.

Ayrıntılar:

- **İptal nedeni ayırt edilir.** `ReplacedByTokenId` doluysa belirteç yenileme ile tüketilmiştir; yeniden gelmesi
  alarmdır. Boşsa çıkışla iptal edilmiştir; yalnızca reddedilir, diğer oturumlar açık kalır.
- **Eşzamanlılık.** "Oku, etkin mi bak, iptal et" üç adım olsaydı aynı belirteçle gelen iki paralel istek ikisi de
  "etkin" görüp iki yeni çift alabilirdi. Tüketme tek cümledir:
  `UPDATE RefreshTokens SET RevokedAt=..., ReplacedByTokenId=... WHERE Id=@id AND RevokedAt IS NULL`. Satırı yalnızca
  biri günceller; etkilenen satır sayısı 0 olan istek yeniden kullanım sayılır.
- **Kapsam.** Şemada "belirteç ailesi" sütunu olmadığı için yeniden kullanımda yalnızca o zincir değil kullanıcının
  **tüm** oturumları kapatılır. Zincirin üst kümesidir; daha katı ve tek sorgudur. Yalnızca etkilenen cihazı kapatmak
  istenirse `RefreshTokens` tablosuna `FamilyId` eklenir.
- **Bilinen bedel.** Aynı belirteci iki sekmeden aynı anda yenileyen meşru istemci de dışarı atılır. Arayüz bunu
  tek uçuş (single-flight) ile önler (`lib/api/client.ts` içindeki `refreshInFlight`).

## Belirteç nerede saklanır

**Sunucuda:** yenileme belirtecinin kendisi değil **SHA-256 özeti** (`RefreshTokens.TokenHash`, benzersiz indeks).
Veritabanı sızsa bile özetlerden belirteç elde edilemez. Parolalardaki gibi yavaş ve tuzlu bir özet (PBKDF2) gerekmez:
onlar *tahmin edilebilir* girdiyi korur; burada girdi 256 bit rastgeledir ve düz özet, belirteci tek sorguda bulmayı
sağlar. Parolalar ise Identity'nin `PasswordHasher`'ı ile (PBKDF2, kullanıcı başına tuz) saklanır.

**İstemcide:** iki seçenek var ve ikisinin de zayıf yanı var.

| Yer | Zayıflık | Not |
|---|---|---|
| `localStorage` (arayüzün şu anki seçimi) | XSS: sayfaya sızan betik belirteci okur | Rotation + reuse detection zararı sınırlar |
| `HttpOnly` + `Secure` + `SameSite` çerez | CSRF (SameSite ile büyük ölçüde kapanır) | Betik okuyamaz; üretimde tercih edilir |

API belirteci yanıt gövdesinde verir; çereze geçmek için yalnızca `refresh`/`logout` uç noktalarının belirteci
çerezden okuması gerekir, servis değişmez.

## Giriş: hangi bilgi sızmaz

- **Bilinmeyen e-posta, yanlış parola ve kilitli hesap aynı yanıtı alır** (401, `auth.invalid_credentials`, aynı
  metin). Ayrı bir "kilitli" hatası iki şey sızdırırdı: e-postanın kayıtlı olduğu ve (kilit sırasında doğru parola
  denenirse) parolanın doğru olduğu; ikincisi kilidi anlamsız kılar. Kilit sürerken parola hiç denenmez.
- **Süre de sızdırmaz.** Bilinmeyen e-postada da bir parola özeti hesaplanır; yoksa "kullanıcı yok" yanıtı belirgin
  biçimde hızlı döner (timing attack).
- **Devre dışı hesap** yalnızca doğru parolayı bilene söylenir (403, `auth.account_disabled`).
- **Kayıt** e-postanın alınmış olduğunu söylemek zorundadır (409); bunu toplu yoklamaya karşı hız sınırı korur.

Kilitleme (Identity): art arda 5 hatalı girişte 5 dakika. Hız sınırı (ASP.NET Core rate limiting): giriş, kayıt ve
yenileme için IP ve uç nokta başına dakikada 10 istek, aşılırsa 429 + `Retry-After`. İkisi farklı saldırıyı keser:
kilit tek hesaba yoğun denemeyi, hız sınırı çok hesaba az sayıda denemeyi (password spraying).

## 401 ile 403

| Kod | Anlamı | İstemci ne yapar | Örnek |
|---|---|---|---|
| 401 Unauthorized | **Kim olduğun bilinmiyor**: belirteç yok, süresi dolmuş, imzası geçersiz | Belirteci yeniler ya da girişe yönlendirir | Belirteçsiz `GET /api/admin/users` |
| 403 Forbidden | **Kim olduğun belli, yetkin yok**; yeniden giriş bir şeyi değiştirmez | Kullanıcıya "yetkiniz yok" der | Yolcu belirteciyle `GET /api/admin/users` |

ASP.NET bunu kendisi ayırır: politika başarısız olduğunda kullanıcı doğrulanmamışsa `Challenge` (401), doğrulanmışsa
`Forbid` (403) üretir. Servisten dönen hatalarda aynı ayrım `ErrorType.Unauthorized` / `ErrorType.Forbidden` ile yapılır.

## Firma kapsamı nasıl uygulanır

Rol denetimi kapıdır, yetmez: `CompanyAdmin` rolü "firma yönetim uç noktalarına girebilir" der, **hangi** firmanın
kaydına dokunabileceğini söylemez. Rol denetimiyle yetinilseydi Poyraz'ın yöneticisi yoldaki kimliği değiştirerek Ege
Yıldızı'nın otobüsünü düzenleyebilirdi (IDOR / broken object level authorization, OWASP API listesinin ilk maddesi).

Firma kimliği giriş anında veritabanından okunup belirtece `company_id` talebi olarak yazılır; istemcinin gönderdiği
bir alandan asla alınmaz. Kural tek yerdedir (`ICurrentUser.CanManageCompany`: Admin hepsini, CompanyAdmin yalnızca
kendi firmasını yönetir) ve üç biçimde kullanılır:

```csharp
// 1. Firma kimliği yoldaysa: tek satır. Yol: api/admin/companies/{companyId:guid}/buses
[Authorize(Policy = CompanyScope.PolicyName)]

// 2. Kaynak önce yüklenmek zorundaysa (yolda otobüs kimliği var, firması veritabanında): serviste
var scope = currentUser.EnsureCanManageCompany(bus.CompanyId);
if (scope.IsFailure) return scope.Error;          // 403 company.forbidden

// 3. Liste ve raporlarda: CompanyAdmin kendi firmasına sabitlenir
var filter = currentUser.ResolveCompanyFilter(query.CompanyId);
if (filter.IsFailure) return filter.Error;
if (filter.Value is { } companyId) trips = trips.Where(t => t.CompanyId == companyId);
```

Birincisi ASP.NET'in **kaynak tabanlı yetkilendirmesidir** (requirement + handler): rol politikası yalnızca
kullanıcıya bakar, işleyici kullanıcıyla kaynağı birlikte değerlendirir. Politika, yolunda `companyId` olmayan bir
uç noktaya yazılırsa izin vermez, reddeder (fail closed).

Rol ya da firma bağı değişince eski erişim belirteci eski talepleri taşır; yenisi en geç bir sonraki yenilemede
gelir, çünkü yenileme rolleri belirteçten değil veritabanından okur.

## Kodda nerede

| Ne | Dosya |
|---|---|
| Uç noktalar | `src/TripWise.Api/Controllers/AuthController.cs`, `Controllers/Admin/UsersController.cs` |
| Giriş, kayıt, yenileme akışı | `src/TripWise.Infrastructure/Auth/AuthService.cs` |
| Belirteç tablosu işlemleri (tek cümlelik tüketme) | `src/TripWise.Infrastructure/Auth/RefreshTokenStore.cs` |
| JWT üretimi | `src/TripWise.Infrastructure/Auth/JwtAccessTokenGenerator.cs` |
| JWT doğrulaması ve rol politikaları (iskelet) | `src/TripWise.Api/Installers/AuthenticationInstaller.cs` |
| Yenileme belirteci üretimi ve özeti | `src/TripWise.Application/Features/Auth/RefreshTokenValue.cs` |
| Parola kuralları, kilitleme eşikleri | `src/TripWise.Infrastructure/Identity/IdentityInstaller.cs` |
| Devre dışı hesap (süresiz kilit) | `src/TripWise.Infrastructure/Identity/AccountStatus.cs` |
| Firma kapsamı yardımcıları | `src/TripWise.Application/Common/Security/CompanyScope.cs` |
| Firma kapsamı politikası | `src/TripWise.Api/Common/Security/CompanyScopeAuthorizationHandler.cs` |
| Hız sınırı | `src/TripWise.Api/Common/RateLimiting/`, `Installers/RateLimitingInstaller.cs` |
| Kullanıcı yönetimi | `src/TripWise.Infrastructure/Users/UserAdminService.cs` |

Kimlik servisi Application'da değil Infrastructure'dadır çünkü `UserManager<ApplicationUser>` bir altyapı
kütüphanesidir; Application yalnızca `IAuthService` arayüzünü bilir.

## Hangi test kanıtlıyor

Entegrasyon testleri gerçek SQL Server'a karşı, sahte kimlik şeması olmadan çalışır
(`tests/TripWise.IntegrationTests/`).

| İddia | Test |
|---|---|
| Kayıt → giriş → `me` | `AuthFlowTests.Register_then_login_then_me_returns_the_same_passenger` |
| Giriş hatası e-postayı ele vermez | `AuthFlowTests.Wrong_password_and_unknown_email_get_the_identical_response` |
| 5 hatalı girişte kilit; doğru parola da reddedilir | `AuthFlowTests.Account_locks_after_repeated_failures_and_rejects_even_the_correct_password` |
| Belirteç veritabanında yalnızca özet | `AuthFlowTests.Refresh_token_is_stored_only_as_a_sha256_hash` |
| Yenileme döngüsü ve zincir | `RefreshTokenTests.Refresh_cycle_can_continue_with_each_new_token` |
| Eski belirteç yeniden kullanılırsa zincir iptal | `RefreshTokenTests.Reusing_an_old_refresh_token_revokes_the_whole_chain` |
| 8 paralel yenilemeden yalnızca 1'i başarılı | `RefreshTokenTests.Parallel_refreshes_with_the_same_token_succeed_at_most_once` |
| Çıkıştan sonra yenileme reddedilir | `RefreshTokenTests.Refresh_after_logout_is_rejected_and_logout_is_idempotent` |
| 401 ile 403 ayrımı | `AuthorizationTests.Role_protected_endpoint_distinguishes_401_from_403` |
| CompanyAdmin başka firmaya erişemez (üç biçimde) | `AuthorizationTests.Company_admin_reaches_own_company_but_not_another_companys_resource` |
| Devre dışı hesap giremez, oturumu kapanır | `UserAdminTests.Disabled_account_cannot_log_in_or_refresh_until_enabled_again` |
| Hız sınırı 429 döner | `RateLimitTests.Login_register_and_refresh_are_limited_per_endpoint_and_return_429_problem_details` |
| JWT, API'nin doğrulama parametrelerinden geçer | `UnitTests/Auth/JwtAccessTokenGeneratorTests` |

## Mülakatta sorulabilecekler

- **Neden yenileme belirteci de JWT değil?** İptal edilebilmesi için zaten veritabanına bakılıyor; içinde bilgi
  taşımasının yararı yok, sızarsa okunacak bir şey olmaması daha iyi.
- **Neden HS256?** Belirteci üreten ve doğrulayan aynı uygulama. Başka servisler de doğrulayacak olsaydı RS256/ES256
  ile yalnızca açık anahtar paylaşılırdı.
- **Rol değişikliği ne zaman yürürlüğe girer?** En geç erişim belirtecinin ömrü kadar sonra (15 dk); yenileme
  rolleri veritabanından okur.
- **Çıkış erişim belirtecini neden iptal etmiyor?** Edemez; JWT durumsuzdur. İstemci onu siler, sunucuda yenileme
  belirteci iptal edilir, erişim belirteci kısa sürede kendiliğinden biter.
- **Hesap neden silinmiyor da devre dışı bırakılıyor?** Rezervasyon ve ödeme kayıtları kullanıcıya bağlıdır.
