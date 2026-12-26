using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TripWise.Application;
using TripWise.Application.Common.DependencyInjection;
using TripWise.Infrastructure;
using TripWise.IntegrationTests.Infrastructure;

namespace TripWise.IntegrationTests.Persistence;

/// <summary>
/// An independent service container connected to a separate, not yet existing database in the same SQL Server container.
/// Only the Application + Infrastructure installers run, without the web application; because the clock is fake,
/// the "restart the next day" scenario can be tested.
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

    /// <summary>Each call opens a new scope: it corresponds to the application being restarted.</summary>
    public AsyncServiceScope NewScope() => _provider.CreateAsyncScope();

    public async ValueTask DisposeAsync()
    {
        await _provider.DisposeAsync();

        SqlConnection.ClearAllPools();
        await using var connection = new SqlConnection(new SqlConnectionStringBuilder(_connectionString) { InitialCatalog = "master" }.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();

        // The name is a GUID generated in this class; it is not user input.
        command.CommandText = $"IF DB_ID('{Name}') IS NOT NULL BEGIN ALTER DATABASE [{Name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{Name}]; END";
        await command.ExecuteNonQueryAsync();
    }
}

/// <summary>A clock the test can move forward.</summary>
internal sealed class AdjustableClock(DateTimeOffset now) : TimeProvider
{
    private DateTimeOffset _now = now;

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;
}
