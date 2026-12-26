using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TripWise.Application.Common.Results;
using TripWise.Application.Common.Security;
using TripWise.Application.Features.Auth;
using TripWise.Domain.Identity;
using TripWise.Infrastructure.Identity;
using TripWise.Infrastructure.Persistence;

namespace TripWise.Infrastructure.Auth;

/// <summary>
/// Kayıt, giriş ve oturum yenileme. Parola özetleme, parola kuralları ve hesap kilitleme ASP.NET Core
/// Identity'nin <see cref="UserManager{TUser}"/> sınıfına bırakılır; bu sınıf akışı ve belirteçleri yönetir.
/// </summary>
internal sealed partial class AuthService(
    UserManager<ApplicationUser> userManager,
    TripWiseDbContext db,
    RefreshTokenStore refreshTokens,
    IAccessTokenGenerator accessTokens,
    ICurrentUser currentUser,
    IOptions<JwtOptions> jwtOptions,
    TimeProvider timeProvider,
    ILogger<AuthService> logger) : IAuthService
{
    private const int MaxIpLength = 45;
    private const int MaxUserAgentLength = 500;

    // Bilinmeyen e-postada da bir parola özeti hesaplanır ki yanıt süresi "kullanıcı var" durumuyla aynı olsun;
    // yoksa saldırgan yalnızca süreye bakarak hangi e-postaların kayıtlı olduğunu çıkarabilir (timing attack).
    // Lazy: değer ilk kullanımda bir kez hesaplanır ve tüm istekler aynı değeri paylaşır.
    private static readonly Lazy<string> DummyPasswordHash = new(() =>
        new PasswordHasher<ApplicationUser>().HashPassword(new ApplicationUser(), Guid.NewGuid().ToString("N")));

    private DateTime UtcNow => timeProvider.GetUtcNow().UtcDateTime;

    public async Task<Result<AuthResponse>> RegisterAsync(RegisterRequest request, ClientInfo client, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(client);

        var email = request.Email!.Trim();

        var user = new ApplicationUser
        {
            Id = Guid.CreateVersion7(),
            UserName = email,
            Email = email,
            FullName = request.FullName!.Trim(),
            CreatedAt = UtcNow,
        };

        // Kullanıcı, rol ataması ve ilk yenileme belirteci birlikte yazılır ya da hiçbiri yazılmaz.
        // "await using": blok bitince transaction kapatılır; Commit çağrılmadıysa geri alınır (rollback).
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // CreateAsync: e-postanın benzersizliğini ve parola kurallarını denetler, parolayı özetleyerek saklar.
        var created = await userManager.CreateAsync(user, request.Password!);

        if (!created.Succeeded)
        {
            return created.ToAppError();
        }

        // Kayıt uç noktası yalnızca yolcu hesabı açar; diğer roller Admin tarafından atanır (/api/admin/users).
        (await userManager.AddToRoleAsync(user, Roles.Passenger)).ThrowIfFailed("yolcu rolü atama");

        var response = await StartSessionAsync(user, [Roles.Passenger], client, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        LogRegistered(logger, user.Id);
        return response;
    }

    public async Task<Result<AuthResponse>> LoginAsync(LoginRequest request, ClientInfo client, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(client);

        var user = await userManager.FindByEmailAsync(request.Email!.Trim());

        if (user is null)
        {
            _ = userManager.PasswordHasher.VerifyHashedPassword(new ApplicationUser(), DummyPasswordHash.Value, request.Password!);
            return AuthErrors.InvalidCredentials;
        }

        if (user.IsDisabled())
        {
            // "Hesap devre dışı" bilgisi yalnızca doğru parolayı bilene verilir. Hatalı denemede sayaç artırılmaz:
            // AccessFailedAsync kilit bitişini birkaç dakika sonrasına çekip süresiz kilidi ezerdi.
            return await userManager.CheckPasswordAsync(user, request.Password!)
                ? AuthErrors.AccountDisabled
                : AuthErrors.InvalidCredentials;
        }

        if (await userManager.IsLockedOutAsync(user))
        {
            // Kilit sürerken parola hiç denenmez ve doğru parola da reddedilir; yanıt yanlış parolayla aynıdır.
            // Ayrı bir "kilitli" hatası dönseydi saldırgan (a) e-postanın kayıtlı olduğunu, (b) kilit sırasında
            // denediği parolanın doğru olup olmadığını öğrenebilirdi.
            LogLockedOutAttempt(logger, user.Id);
            return AuthErrors.InvalidCredentials;
        }

        if (!await userManager.CheckPasswordAsync(user, request.Password!))
        {
            // Sayaç bir artar; eşik (Lockout.MaxFailedAccessAttempts) aşılınca Identity hesabı
            // Lockout.DefaultLockoutTimeSpan kadar kilitler ve sayacı sıfırlar.
            (await userManager.AccessFailedAsync(user)).ThrowIfFailed("hatalı giriş sayacı");

            if (await userManager.IsLockedOutAsync(user))
            {
                LogLockedOut(logger, user.Id);
            }

            return AuthErrors.InvalidCredentials;
        }

        if (user.AccessFailedCount > 0)
        {
            (await userManager.ResetAccessFailedCountAsync(user)).ThrowIfFailed("hatalı giriş sayacını sıfırlama");
        }

        await refreshTokens.DeleteExpiredForUserAsync(user.Id, UtcNow, cancellationToken);

        var roles = await userManager.GetRolesAsync(user);
        return await StartSessionAsync(user, roles, client, cancellationToken);
    }

    public async Task<Result<AuthResponse>> RefreshAsync(RefreshRequest request, ClientInfo client, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(client);

        var now = UtcNow;
        var current = await refreshTokens.FindByHashAsync(RefreshTokenValue.Hash(request.RefreshToken!), cancellationToken);

        if (current is null)
        {
            return AuthErrors.InvalidRefreshToken;
        }

        if (current.RevokedAt is not null)
        {
            // ReplacedByTokenId doluysa bu belirteç daha önce yenileme için kullanılmış ve yerine yenisi verilmiştir.
            // Meşru istemci eski belirteci bir daha göndermez; demek ki belirteç iki ayrı elde. Hangisinin saldırgan
            // olduğu bilinemez, bu yüzden kullanıcının tüm oturumları kapatılır ve yeniden giriş istenir.
            // (Çıkışla iptal edilen belirteçte ReplacedByTokenId boştur; o yalnızca reddedilir.)
            if (current.ReplacedByTokenId is not null)
            {
                await RevokeAllSessionsAsync(current.UserId, now, cancellationToken);
            }

            return AuthErrors.InvalidRefreshToken;
        }

        if (current.ExpiresAt <= now)
        {
            return AuthErrors.InvalidRefreshToken;
        }

        // Roller ve firma bağı belirteçten değil veritabanından okunur: Admin bir rolü geri aldıysa ya da hesabı
        // kapattıysa bu en geç bir sonraki yenilemede (erişim belirtecinin ömrü kadar sonra) yürürlüğe girer.
        var user = await userManager.FindByIdAsync(current.UserId.ToString());

        if (user is null || user.IsDisabled())
        {
            await refreshTokens.RevokeAllForUserAsync(current.UserId, now, cancellationToken);
            return AuthErrors.InvalidRefreshToken;
        }

        var roles = await userManager.GetRolesAsync(user);
        var (next, nextValue) = NewRefreshToken(user.Id, client, now);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // Döndürme (rotation): eski belirteç tek bir UPDATE ile tüketilir. Aynı belirteçle paralel gelen ikinci
        // istek burada 0 satır günceller; o da yeniden kullanım sayılır.
        if (!await refreshTokens.TryConsumeAsync(current.Id, next.Id, now, cancellationToken))
        {
            await transaction.RollbackAsync(cancellationToken);
            await RevokeAllSessionsAsync(current.UserId, now, cancellationToken);
            return AuthErrors.InvalidRefreshToken;
        }

        await refreshTokens.AddAsync(next, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return BuildResponse(user, roles, nextValue);
    }

    public async Task<Result> LogoutAsync(LogoutRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        // Belirteç bilinmiyorsa ya da zaten iptal edilmişse de başarı döner: çıkış yinelenebilir (idempotent)
        // olmalı ve yanıt bir belirtecin geçerli olup olmadığını ele vermemeli.
        await refreshTokens.RevokeAsync(RefreshTokenValue.Hash(request.RefreshToken!), UtcNow, cancellationToken);
        return Result.Success();
    }

    public async Task<Result<UserDto>> GetCurrentUserAsync(CancellationToken cancellationToken)
    {
        var user = await userManager.FindByIdAsync(currentUser.RequireUserId().ToString());

        if (user is null || user.IsDisabled())
        {
            return AuthErrors.SessionInvalid;
        }

        return ToDto(user, await userManager.GetRolesAsync(user));
    }

    private async Task<AuthResponse> StartSessionAsync(
        ApplicationUser user,
        IEnumerable<string> roles,
        ClientInfo client,
        CancellationToken cancellationToken)
    {
        var (token, value) = NewRefreshToken(user.Id, client, UtcNow);
        await refreshTokens.AddAsync(token, cancellationToken);
        return BuildResponse(user, roles, value);
    }

    // Dönen ikili (tuple): veritabanına yazılacak kayıt (yalnızca özet içerir) ve istemciye verilecek ham değer.
    // Ham değer hiçbir yere kaydedilmez; bu yanıttan sonra sunucu onu bir daha göremez.
    private (RefreshToken Token, string Value) NewRefreshToken(Guid userId, ClientInfo client, DateTime now)
    {
        var value = RefreshTokenValue.Generate();

        var token = new RefreshToken
        {
            UserId = userId,
            TokenHash = RefreshTokenValue.Hash(value),
            CreatedAt = now,
            ExpiresAt = now.AddDays(jwtOptions.Value.RefreshTokenDays),
            CreatedByIp = Truncate(client.IpAddress, MaxIpLength),
            UserAgent = Truncate(client.UserAgent, MaxUserAgentLength),
        };

        return (token, value);
    }

    private AuthResponse BuildResponse(ApplicationUser user, IEnumerable<string> roles, string refreshTokenValue)
    {
        var dto = ToDto(user, roles);
        var accessToken = accessTokens.Create(dto);
        return new AuthResponse(accessToken.Value, refreshTokenValue, accessToken.ExpiresAt, dto);
    }

    private async Task RevokeAllSessionsAsync(Guid userId, DateTime now, CancellationToken cancellationToken)
    {
        var revoked = await refreshTokens.RevokeAllForUserAsync(userId, now, cancellationToken);
        LogReuseDetected(logger, userId, revoked);
    }

    private static UserDto ToDto(ApplicationUser user, IEnumerable<string> roles) =>
        new(user.Id, user.Email ?? string.Empty, user.FullName ?? string.Empty, [.. roles.Order(StringComparer.Ordinal)], user.CompanyId);

    private static string? Truncate(string? value, int maxLength) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Length <= maxLength ? value : value[..maxLength];

    [LoggerMessage(Level = LogLevel.Information, Message = "Yeni yolcu hesabı açıldı: {UserId}")]
    private static partial void LogRegistered(ILogger logger, Guid userId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Hesap art arda hatalı giriş nedeniyle kilitlendi: {UserId}")]
    private static partial void LogLockedOut(ILogger logger, Guid userId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Kilitli hesaba giriş denemesi: {UserId}")]
    private static partial void LogLockedOutAttempt(ILogger logger, Guid userId);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Yenileme belirteci yeniden kullanıldı; kullanıcının tüm oturumları kapatıldı: {UserId} ({RevokedCount} belirteç)")]
    private static partial void LogReuseDetected(ILogger logger, Guid userId, int revokedCount);
}
