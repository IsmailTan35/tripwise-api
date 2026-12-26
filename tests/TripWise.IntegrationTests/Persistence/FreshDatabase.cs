using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TripWise.Application;
using TripWise.Application.Common.DependencyInjection;
using TripWise.Infrastructure;
using TripWise.IntegrationTests.Infrastructure;

namespace TripWise.IntegrationTests.Persistence;

/// <summary>
/// Aynı SQL Server konteynerinde, henüz var olmayan ayrı bir veritabanına bağlı bağımsız bir servis kabı.
/// Web uygulaması olmadan yalnızca Application + Infrastructure installer'ları çalışır; saat sahte olduğu için
/// "ertesi gün yeniden açılma" senaryosu sınanabilir.
/// </summary>
internal sealed class FreshDatabase : IAsyncDisposable
{
    private readonly string _connectionString;
    private readonly ServiceProvider _provider;

    public FreshDatabase(TripWiseApiFactory factory, int seedDays, DateTimeOffset now)
    {
        Name = $"TripWise_Fresh_{Guid.NewGuid():N}";
        _connectionString = factory.SqlConnectionStringFor(Name);
        Clock = new AdjustableClock(now);

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:SqlServer"] = _connectionString,
                ["ConnectionStrings:Redis"] = factory.RedisConnectionString,
                ["Database:MigrateOnStartup"] = "true",
                ["Seed:Enabled"] = "true",
                ["Seed:Days"] = seedDays.ToString(global::System.Globalization.CultureInfo.InvariantCulture),
                ["Seed:AdminPassword"] = factory.SeedUserPassword,
                ["Seed:CompanyAdminPassword"] = factory.SeedUserPassword,
                ["Seed:PassengerPassword"] = factory.SeedUserPassword,
            })
            .Build();

        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddLogging();
        services.AddSingleton<TimeProvider>(Clock);
        services.AddInstallersFromAssemblies(configuration, ApplicationAssembly.Instance, InfrastructureAssembly.Instance);

        _provider = services.BuildServiceProvider(validateScopes: true);
    }

    public string Name { get; }

    public AdjustableClock Clock { get; }

    /// <summary>Her çağrı yeni bir kapsam (scope) açar: uygulamanın yeniden başlatılmasına karşılık gelir.</summary>
    public AsyncServiceScope NewScope() => _provider.CreateAsyncScope();

    public async ValueTask DisposeAsync()
    {
        await _provider.DisposeAsync();

        SqlConnection.ClearAllPools();
        await using var connection = new SqlConnection(new SqlConnectionStringBuilder(_connectionString) { InitialCatalog = "master" }.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();

        // Ad bu sınıfta üretilen bir GUID'dir; kullanıcı girdisi değildir.
        command.CommandText = $"IF DB_ID('{Name}') IS NOT NULL BEGIN ALTER DATABASE [{Name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{Name}]; END";
        await command.ExecuteNonQueryAsync();
    }
}

/// <summary>Testin ileri alabildiği saat.</summary>
internal sealed class AdjustableClock(DateTimeOffset now) : TimeProvider
{
    private DateTimeOffset _now = now;

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;
}
