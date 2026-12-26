using System.Net.Http.Headers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Respawn;
using StackExchange.Redis;
using Testcontainers.MsSql;
using Testcontainers.Redis;
using TripWise.Application.Common.Security;
using TripWise.Infrastructure.Identity;
using TripWise.Infrastructure.Persistence.Seed;

namespace TripWise.IntegrationTests.Infrastructure;

/// <summary>
/// Entegrasyon testlerinin ortak düzeneği. Gerçek SQL Server 2025 ve Redis konteynerlerini rastgele portlarda
/// başlatır (compose yığınından bağımsız), ardından API'yi bellekte ayağa kaldırır: Program.cs aynen çalışır,
/// migration'lar uygulanır ve seed eklenir. Tüm test sınıfları bu tek örneği paylaşır
/// (bkz. <see cref="IntegrationTestGroup"/>).
/// </summary>
public sealed class TripWiseApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    /// <summary>Testlerde üretilen sefer günü sayısı; küçük tutulur ki sıfırlama hızlı olsun.</summary>
    public const int SeedDays = 3;

    private const string DatabaseName = "TripWise_Tests";

    private readonly MsSqlContainer _sqlServer = new MsSqlBuilder(TestImages.SqlServer).Build();
    private readonly RedisContainer _redis = new RedisBuilder(TestImages.Redis).Build();

    // Gizli değerler koda yazılmaz; her test çalıştırmasında yeniden üretilir.
    private readonly string _signingKey = $"{Guid.NewGuid():N}{Guid.NewGuid():N}";
    private Respawner? _respawner;

    /// <summary>Seed kullanıcılarının (admin, firma yöneticisi, yolcu) bu çalıştırmaya özel parolası.</summary>
    public string SeedUserPassword { get; } = $"Tw!{Guid.NewGuid():N}";

    public string SqlConnectionString =>
        new SqlConnectionStringBuilder(_sqlServer.GetConnectionString()) { InitialCatalog = DatabaseName }.ConnectionString;

    /// <summary>Aynı SQL Server konteynerinde başka bir veritabanına bağlantı dizesi (ör. boş veritabanı testleri).</summary>
    public string SqlConnectionStringFor(string databaseName) =>
        new SqlConnectionStringBuilder(_sqlServer.GetConnectionString()) { InitialCatalog = databaseName }.ConnectionString;

    public string RedisConnectionString => $"{_redis.GetConnectionString()},allowAdmin=true";

    public TestJwt Jwt => new(Services.GetRequiredService<IOptions<JwtOptions>>().Value);

    public async ValueTask InitializeAsync()
    {
        await Task.WhenAll(_sqlServer.StartAsync(), _redis.StartAsync());

        // Services'e ilk erişim uygulamayı başlatır: Program.cs çalışır, migration ve seed yapılır.
        _ = Services;
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await _sqlServer.DisposeAsync();
        await _redis.DisposeAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");

        // UseSetting ile verilen değerler, Program.cs yapılandırmayı okumadan önce yerine oturur.
        builder.UseSetting("ConnectionStrings:SqlServer", SqlConnectionString);
        builder.UseSetting("ConnectionStrings:Redis", RedisConnectionString);
        builder.UseSetting("Jwt:SigningKey", _signingKey);

        // Kimlik uç noktalarının hız sınırı testlerde kapalıdır (tüm testler aynı "IP"den gelir); sınırı sınayan test
        // WithWebHostBuilder ile kendi düşük sınırını verir.
        builder.UseSetting("RateLimiting:Auth:Enabled", "false");

        // Arka plan işleri ortak örnekte kapalıdır: testler veriyi adım adım kurar ve işin ne zaman çalışacağına
        // kendileri karar verir (servisi doğrudan çağırarak ya da WithWebHostBuilder ile işi açık bir kopya başlatarak).
        builder.UseSetting("Jobs:ReservationExpiration:Enabled", "false");
        builder.UseSetting("Jobs:Outbox:Enabled", "false");

        builder.UseSetting("Seed:Enabled", "true");
        builder.UseSetting("Seed:Days", SeedDays.ToString(System.Globalization.CultureInfo.InvariantCulture));
        builder.UseSetting("Seed:AdminPassword", SeedUserPassword);
        builder.UseSetting("Seed:CompanyAdminPassword", SeedUserPassword);
        builder.UseSetting("Seed:PassengerPassword", SeedUserPassword);
        builder.UseSetting("Log:Format", "text");
        builder.UseSetting("Serilog:MinimumLevel:Default", "Warning");

        // Yalnızca testte var olan yoklama uç noktaları (ProbeController) uygulamaya eklenir.
        builder.ConfigureTestServices(services =>
            services.AddControllers().AddApplicationPart(typeof(ProbeController).Assembly));
    }

    /// <summary>Kimliksiz istemci.</summary>
    public HttpClient CreateAnonymousClient() => CreateClient();

    /// <summary>
    /// İstenen rolle kimliği doğrulanmış istemci. Kullanıcının veritabanında bulunması gerekmez; yabancı anahtar
    /// gerektiren senaryolarda (rezervasyon vb.) <see cref="GetSeedUserIdAsync"/> ile gerçek bir kimlik verin.
    /// </summary>
    public HttpClient CreateClientAs(string role, Guid? userId = null, Guid? companyId = null)
    {
        var client = CreateClient();
        var token = Jwt.Create(userId ?? Guid.NewGuid(), [role], companyId);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    /// <summary>Seed ile oluşturulan kullanıcının kimliği (bkz. <see cref="SeedUsers"/>).</summary>
    public async Task<Guid> GetSeedUserIdAsync(string email)
    {
        await using var scope = Services.CreateAsyncScope();
        var user = await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().FindByEmailAsync(email)
            ?? throw new InvalidOperationException($"Seed kullanıcısı bulunamadı: {email}");
        return user.Id;
    }

    /// <summary>
    /// Veriyi başlangıç durumuna döndürür: Respawn tüm tabloları (yabancı anahtar sırasına göre) boşaltır,
    /// ardından seed yeniden çalışır ve Redis temizlenir. Veri değiştiren test sınıfları bunu
    /// <c>InitializeAsync</c> içinde çağırır; yalnızca okuyan testlerin çağırması gerekmez.
    /// </summary>
    public async Task ResetDatabaseAsync()
    {
        await using (var connection = new SqlConnection(SqlConnectionString))
        {
            await connection.OpenAsync();

            _respawner ??= await Respawner.CreateAsync(connection, new RespawnerOptions
            {
                DbAdapter = DbAdapter.SqlServer,
                TablesToIgnore = ["__EFMigrationsHistory"],
            });

            await _respawner.ResetAsync(connection);
        }

        await using var scope = Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<DatabaseSeeder>().SeedAsync();

        var redis = scope.ServiceProvider.GetRequiredService<IConnectionMultiplexer>();

        foreach (var endpoint in redis.GetEndPoints())
        {
            await redis.GetServer(endpoint).FlushDatabaseAsync();
        }
    }
}
