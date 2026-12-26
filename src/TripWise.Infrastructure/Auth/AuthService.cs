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
/// Registration, login and session refresh. Password hashing, password rules and account lockout are left to
/// ASP.NET Core Identity's <see cref="UserManager{TUser}"/> class; this class manages the flow and the tokens.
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

    // A password hash is computed for an unknown e-mail too, so the response time matches the "user exists" case;
    // otherwise an attacker could infer which e-mails are registered just by looking at the timing (timing attack).
    // Lazy: the value is computed once on first use and all requests share the same value.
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

        // The user, the role assignment and the first refresh token are written together or not at all.
        // "await using": the transaction is closed when the block ends; if Commit was not called it is rolled back.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // CreateAsync: checks e-mail uniqueness and the password rules, and stores the password hashed.
        var created = await userManager.CreateAsync(user, request.Password!);

        if (!created.Succeeded)
        {
            return created.ToAppError();
        }

        // The registration endpoint only creates passenger accounts; other roles are assigned by an Admin (/api/admin/users).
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
            // The "account disabled" information is only given to someone who knows the correct password. The counter
            // is not incremented on a failed attempt: AccessFailedAsync would move the lockout end to a few minutes
            // from now and overwrite the indefinite lock.
            return await userManager.CheckPasswordAsync(user, request.Password!)
                ? AuthErrors.AccountDisabled
                : AuthErrors.InvalidCredentials;
        }

        if (await userManager.IsLockedOutAsync(user))
        {
            // While locked out the password is never checked and the correct password is rejected too; the response
            // is the same as for a wrong password. If a separate "locked" error were returned, an attacker could learn
            // (a) that the e-mail is registered and (b) whether the password tried during the lockout was correct.
            LogLockedOutAttempt(logger, user.Id);
            return AuthErrors.InvalidCredentials;
        }

        if (!await userManager.CheckPasswordAsync(user, request.Password!))
        {
            // The counter goes up by one; once the threshold (Lockout.MaxFailedAccessAttempts) is exceeded, Identity
            // locks the account for Lockout.DefaultLockoutTimeSpan and resets the counter.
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
            // If ReplacedByTokenId is set, this token was already used for a refresh and a new one was issued in its place.
            // A legitimate client never sends the old token again, so the token is in two different hands. There is no
            // way to know which one is the attacker, so all of the user's sessions are closed and a new login is required.
            // (For a token revoked by logout ReplacedByTokenId is empty; that one is simply rejected.)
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

        // Roles and the company link are read from the database, not from the token: if an Admin revoked a role or
        // disabled the account, it takes effect at the next refresh at the latest (after one access token lifetime).
        var user = await userManager.FindByIdAsync(current.UserId.ToString());

        if (user is null || user.IsDisabled())
        {
            await refreshTokens.RevokeAllForUserAsync(current.UserId, now, cancellationToken);
            return AuthErrors.InvalidRefreshToken;
        }

        var roles = await userManager.GetRolesAsync(user);
        var (next, nextValue) = NewRefreshToken(user.Id, client, now);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // Rotation: the old token is consumed with a single UPDATE. A second parallel request with the same token
        // updates 0 rows here; that also counts as reuse.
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

        // Success is returned even if the token is unknown or already revoked: logout must be idempotent
        // and the response must not reveal whether a token is valid.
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

    // The returned tuple: the record to write to the database (contains only the hash) and the raw value for the client.
    // The raw value is not stored anywhere; after this response the server never sees it again.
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
