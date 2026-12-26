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
/// Shared fixture of the integration tests. Starts real SQL Server 2025 and Redis containers on random ports
/// (independent of the compose stack), then brings the API up in memory: Program.cs runs as is,
/// the migrations are applied and the seed is inserted. All test classes share this single instance
/// (see <see cref="IntegrationTestGroup"/>).
/// </summary>
public sealed class TripWiseApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    /// <summary>Number of trip days generated in the tests; kept small so that the reset is fast.</summary>
    public const int SeedDays = 3;

    private const string DatabaseName = "TripWise_Tests";

    private readonly MsSqlContainer _sqlServer = new MsSqlBuilder(TestImages.SqlServer).Build();
    private readonly RedisContainer _redis = new RedisBuilder(TestImages.Redis).Build();

    // Secrets are not written in code; they are regenerated on every test run.
    private readonly string _signingKey = $"{Guid.NewGuid():N}{Guid.NewGuid():N}";
    private Respawner? _respawner;

    /// <summary>The seed users' (admin, company admin, passenger) password, specific to this run.</summary>
    public string SeedUserPassword { get; } = $"Tw!{Guid.NewGuid():N}";

    public string SqlConnectionString =>
        new SqlConnectionStringBuilder(_sqlServer.GetConnectionString()) { InitialCatalog = DatabaseName }.ConnectionString;

    /// <summary>Connection string to another database in the same SQL Server container (e.g. empty-database tests).</summary>
    public string SqlConnectionStringFor(string databaseName) =>
        new SqlConnectionStringBuilder(_sqlServer.GetConnectionString()) { InitialCatalog = databaseName }.ConnectionString;

    public string RedisConnectionString => $"{_redis.GetConnectionString()},allowAdmin=true";

    public TestJwt Jwt => new(Services.GetRequiredService<IOptions<JwtOptions>>().Value);

    public async ValueTask InitializeAsync()
    {
        await Task.WhenAll(_sqlServer.StartAsync(), _redis.StartAsync());

        // The first access to Services starts the application: Program.cs runs, the migration and seed are performed.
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

        // Values given with UseSetting are in place before Program.cs reads the configuration.
        builder.UseSetting("ConnectionStrings:SqlServer", SqlConnectionString);
        builder.UseSetting("ConnectionStrings:Redis", RedisConnectionString);
        builder.UseSetting("Jwt:SigningKey", _signingKey);

        // The rate limit of the auth endpoints is off in tests (all tests come from the same "IP"); the test that exercises the limit
        // supplies its own low limit with WithWebHostBuilder.
        builder.UseSetting("RateLimiting:Auth:Enabled", "false");

        // Background jobs are off in the shared instance: the tests set up data step by step and decide themselves when the job
        // runs (by calling the service directly or by starting a replica with the job enabled via WithWebHostBuilder).
        builder.UseSetting("Jobs:ReservationExpiration:Enabled", "false");
        builder.UseSetting("Jobs:Outbox:Enabled", "false");

        builder.UseSetting("Seed:Enabled", "true");
        builder.UseSetting("Seed:Days", SeedDays.ToString(System.Globalization.CultureInfo.InvariantCulture));
        builder.UseSetting("Seed:AdminPassword", SeedUserPassword);
        builder.UseSetting("Seed:CompanyAdminPassword", SeedUserPassword);
        builder.UseSetting("Seed:PassengerPassword", SeedUserPassword);
        builder.UseSetting("Log:Format", "text");
        builder.UseSetting("Serilog:MinimumLevel:Default", "Warning");

        // The probe endpoints that exist only in tests (ProbeController) are added to the application.
        builder.ConfigureTestServices(services =>
            services.AddControllers().AddApplicationPart(typeof(ProbeController).Assembly));
    }

    /// <summary>Unauthenticated client.</summary>
    public HttpClient CreateAnonymousClient() => CreateClient();

    /// <summary>
    /// A client authenticated with the requested role. The user need not exist in the database; in scenarios that
    /// require a foreign key (reservations etc.) pass a real id via <see cref="GetSeedUserIdAsync"/>.
    /// </summary>
    public HttpClient CreateClientAs(string role, Guid? userId = null, Guid? companyId = null)
    {
        var client = CreateClient();
        var token = Jwt.Create(userId ?? Guid.NewGuid(), [role], companyId);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    /// <summary>Id of the user created by the seed (see <see cref="SeedUsers"/>).</summary>
    public async Task<Guid> GetSeedUserIdAsync(string email)
    {
        await using var scope = Services.CreateAsyncScope();
        var user = await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().FindByEmailAsync(email)
            ?? throw new InvalidOperationException($"Seed kullanıcısı bulunamadı: {email}");
        return user.Id;
    }

    /// <summary>
    /// Resets the data to its initial state: Respawn empties all tables (in foreign key order),
    /// then the seed runs again and Redis is flushed. Test classes that modify data call this
    /// in <c>InitializeAsync</c>; tests that only read do not need to call it.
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
