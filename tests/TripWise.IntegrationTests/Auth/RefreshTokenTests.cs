using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TripWise.Application.Features.Auth;
using TripWise.IntegrationTests.Infrastructure;
using TripWise.Infrastructure.Persistence;

namespace TripWise.IntegrationTests.Auth;

/// <summary>Yenileme belirteci: döndürme (rotation), yeniden kullanımın saptanması (reuse detection), çıkış.</summary>
[Collection(IntegrationTestGroup.Name)]
public sealed class RefreshTokenTests(TripWiseApiFactory factory) : IAsyncLifetime
{
    private readonly HttpClient _client = factory.CreateAnonymousClient();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => await factory.ResetDatabaseAsync();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Refresh_returns_a_new_pair_and_the_new_access_token_works()
    {
        var first = await _client.RegisterAsync(AuthApi.NewEmail(), AuthApi.NewPassword());

        var second = await _client.RefreshAsync(first.RefreshToken);

        Assert.NotEqual(first.RefreshToken, second.RefreshToken);
        Assert.NotEqual(first.AccessToken, second.AccessToken);
        Assert.Equal(first.User.Id, second.User.Id);

        var me = await factory.CreateClientWithToken(second.AccessToken).GetFromJsonAsync<UserDto>("/api/auth/me", Ct);
        Assert.Equal(first.User.Id, me!.Id);
    }

    [Fact]
    public async Task Refresh_cycle_can_continue_with_each_new_token()
    {
        var current = await _client.RegisterAsync(AuthApi.NewEmail(), AuthApi.NewPassword());

        for (var i = 0; i < 3; i++)
        {
            current = await _client.RefreshAsync(current.RefreshToken);
        }

        // Zincir veritabanında izlenebilir: her eski belirteç iptal edilmiş ve yerine geçeni gösteriyor.
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TripWiseDbContext>();
        var tokens = await db.RefreshTokens.AsNoTracking().Where(t => t.UserId == current.User.Id).ToListAsync(Ct);

        Assert.Equal(4, tokens.Count);

        var active = Assert.Single(tokens, t => t.RevokedAt is null);
        Assert.Equal(RefreshTokenValue.Hash(current.RefreshToken), active.TokenHash);
        Assert.All(tokens.Where(t => t.RevokedAt is not null), t => Assert.NotNull(t.ReplacedByTokenId));
        Assert.Contains(tokens, t => t.ReplacedByTokenId == active.Id);
    }

    [Fact]
    public async Task Reusing_an_old_refresh_token_revokes_the_whole_chain()
    {
        var login = await _client.RegisterAsync(AuthApi.NewEmail(), AuthApi.NewPassword());
        var rotated = await _client.RefreshAsync(login.RefreshToken);

        // Eski belirteç ikinci kez geliyor: çalınmış olabilir.
        var reuse = await _client.PostRefreshAsync(login.RefreshToken);

        Assert.Equal(HttpStatusCode.Unauthorized, reuse.StatusCode);
        Assert.Equal("auth.invalid_refresh_token", (await reuse.ReadProblemAsync()).GetProperty("code").GetString());

        // Zincirin en yeni, o ana dek geçerli belirteci de artık çalışmaz: kullanıcı yeniden giriş yapmalı.
        var afterReuse = await _client.PostRefreshAsync(rotated.RefreshToken);
        Assert.Equal(HttpStatusCode.Unauthorized, afterReuse.StatusCode);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TripWiseDbContext>();
        Assert.False(await db.RefreshTokens.AnyAsync(t => t.UserId == login.User.Id && t.RevokedAt == null, Ct));
    }

    [Fact]
    public async Task Reuse_closes_the_users_other_sessions_but_not_other_users()
    {
        var (email, password) = (AuthApi.NewEmail(), AuthApi.NewPassword());
        var phone = await _client.RegisterAsync(email, password);
        var laptop = await _client.LoginAsync(email, password);
        var bystander = await _client.RegisterAsync(AuthApi.NewEmail(), AuthApi.NewPassword());

        await _client.RefreshAsync(phone.RefreshToken);
        await _client.PostRefreshAsync(phone.RefreshToken);

        Assert.Equal(HttpStatusCode.Unauthorized, (await _client.PostRefreshAsync(laptop.RefreshToken)).StatusCode);
        await _client.RefreshAsync(bystander.RefreshToken);
    }

    [Fact]
    public async Task Parallel_refreshes_with_the_same_token_succeed_at_most_once()
    {
        var login = await _client.RegisterAsync(AuthApi.NewEmail(), AuthApi.NewPassword());

        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => _client.PostRefreshAsync(login.RefreshToken)));

        // Belirteç tek kullanımlıktır: eşzamanlı isteklerden yalnızca biri onu tüketebilir.
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Equal(7, responses.Count(r => r.StatusCode == HttpStatusCode.Unauthorized));

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TripWiseDbContext>();
        Assert.Equal(2, await db.RefreshTokens.CountAsync(t => t.UserId == login.User.Id, Ct));
    }

    [Fact]
    public async Task Refresh_after_logout_is_rejected_and_logout_is_idempotent()
    {
        var login = await _client.RegisterAsync(AuthApi.NewEmail(), AuthApi.NewPassword());

        Assert.Equal(HttpStatusCode.NoContent, (await _client.PostLogoutAsync(login.RefreshToken)).StatusCode);

        var refresh = await _client.PostRefreshAsync(login.RefreshToken);
        Assert.Equal(HttpStatusCode.Unauthorized, refresh.StatusCode);
        Assert.Equal("auth.invalid_refresh_token", (await refresh.ReadProblemAsync()).GetProperty("code").GetString());

        // İkinci çıkış ve bilinmeyen belirteçle çıkış da 204 döner.
        Assert.Equal(HttpStatusCode.NoContent, (await _client.PostLogoutAsync(login.RefreshToken)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await _client.PostLogoutAsync(RefreshTokenValue.Generate())).StatusCode);
    }

    [Fact]
    public async Task Logout_ends_only_that_session()
    {
        var (email, password) = (AuthApi.NewEmail(), AuthApi.NewPassword());
        var phone = await _client.RegisterAsync(email, password);
        var laptop = await _client.LoginAsync(email, password);

        await _client.PostLogoutAsync(phone.RefreshToken);

        // Çıkışla iptal edilen belirteci yeniden göndermek "yeniden kullanım" sayılmaz; diğer oturum açık kalır.
        Assert.Equal(HttpStatusCode.Unauthorized, (await _client.PostRefreshAsync(phone.RefreshToken)).StatusCode);
        await _client.RefreshAsync(laptop.RefreshToken);
    }

    [Fact]
    public async Task Unknown_or_expired_refresh_token_is_rejected()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await _client.PostRefreshAsync(RefreshTokenValue.Generate())).StatusCode);

        var login = await _client.RegisterAsync(AuthApi.NewEmail(), AuthApi.NewPassword());

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TripWiseDbContext>();
            await db.RefreshTokens
                .Where(t => t.UserId == login.User.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.ExpiresAt, DateTime.UtcNow.AddMinutes(-1)), Ct);
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await _client.PostRefreshAsync(login.RefreshToken)).StatusCode);
    }

    [Fact]
    public async Task Empty_refresh_token_returns_400()
    {
        var response = await _client.PostAsJsonAsync("/api/auth/refresh", new { }, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await response.ReadProblemAsync()).GetProperty("errors").TryGetProperty("refreshToken", out _));
    }
}
