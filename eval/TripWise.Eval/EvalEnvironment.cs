using System.Collections.Concurrent;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.MsSql;
using TripWise.AI;
using TripWise.Application;
using TripWise.Application.Common.DependencyInjection;
using TripWise.Application.Common.Security;
using TripWise.Application.Features.Reservations;
using TripWise.Infrastructure;
using TripWise.Infrastructure.Persistence;

namespace TripWise.Eval;

/// <summary>
/// The environment the evaluation runs in: a temporary SQL Server 2025 started with Testcontainers (the database in the
/// compose stack is not touched) and the application's real services. For each configuration trial a new service container
/// bound to the same database is built; this way settings are read from configuration as in the application, with no special path in code.
/// </summary>
internal sealed class EvalEnvironment : IAsyncDisposable
{
    private const string SqlServerImage = "mcr.microsoft.com/mssql/server:2025-latest";
    private const string DatabaseName = "TripWise_Eval";

    private readonly MsSqlContainer _sqlServer = new MsSqlBuilder(SqlServerImage).Build();
    private readonly ConcurrentDictionary<string, Embedding<float>> _embeddingCache = new(StringComparer.Ordinal);
    private readonly string _policiesPath;

    private EvalEnvironment(string policiesPath)
    {
        _policiesPath = policiesPath;
    }

    public string SqlServerVersion { get; private set; } = "?";

    /// <summary>Whether full-text search (CONTAINSTABLE/FREETEXTTABLE) is installed in the image.</summary>
    public bool FullTextInstalled { get; private set; }

    private string ConnectionString =>
        new SqlConnectionStringBuilder(_sqlServer.GetConnectionString()) { InitialCatalog = DatabaseName }.ConnectionString;

    public static async Task<EvalEnvironment> StartAsync(string policiesPath, CancellationToken cancellationToken)
    {
        var environment = new EvalEnvironment(policiesPath);
        await environment._sqlServer.StartAsync(cancellationToken);

        // Migrations and companies (for the documents' company foreign key) come from the application's own initializer.
        await using (var provider = environment.BuildServices(new Dictionary<string, string?>()))
        {
            await provider.InitializeDatabaseAsync(cancellationToken);
        }

        await using var connection = new SqlConnection(environment.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT CAST(SERVERPROPERTY('ProductVersion') AS nvarchar(50)), CAST(FULLTEXTSERVICEPROPERTY('IsFullTextInstalled') AS int)";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        await reader.ReadAsync(cancellationToken);
        environment.SqlServerVersion = reader.GetString(0);
        environment.FullTextInstalled = !await reader.IsDBNullAsync(1, cancellationToken) && reader.GetInt32(1) == 1;

        return environment;
    }

    /// <summary>
    /// Service container for the assistant evaluation: the application's default RAG and assistant settings (what is measured
    /// is the configuration that actually runs), a fixed session owner instead of HTTP and a no-op lock instead of the Redis lock.
    /// </summary>
    public ServiceProvider BuildAssistantServices(int seedDays) =>
        BuildServices(
            new Dictionary<string, string?>
            {
                ["Seed:Days"] = seedDays.ToString(System.Globalization.CultureInfo.InvariantCulture),

                // The seeder does not create users without a password. Since nobody will sign in as this user, the password
                // is random and specific to the run; the database is also deleted when the run ends.
                ["Seed:PassengerPassword"] = $"Eval-{Guid.NewGuid():N}-Aa1!",
            },
            services =>
            {
                var user = new EvalCurrentUser();
                services.AddSingleton(user);
                services.AddSingleton<ICurrentUser>(user);

                foreach (var descriptor in services.Where(d => d.ServiceType == typeof(ISeatHoldLock)).ToList())
                {
                    services.Remove(descriptor);
                }

                services.AddSingleton<ISeatHoldLock, NoSeatHoldLock>();

                // The assistant's warnings (e.g. an answer blocked by the output check) go to the console: the "why was it
                // changed" question in the report can only be answered by seeing the model's original answer.
                services.AddSingleton<Microsoft.Extensions.Logging.ILoggerProvider, AssistantWarningLogger>();
            });

    /// <summary>Builds a service container bound to the same database with the given "Knowledge:*" settings.</summary>
    public ServiceProvider BuildServices(IReadOnlyDictionary<string, string?> knowledgeSettings, Action<IServiceCollection>? configure = null)
    {
        var values = new Dictionary<string, string?>
        {
            ["ConnectionStrings:SqlServer"] = ConnectionString,

            // Redis is not used in the evaluation; the connection is only established if the service is resolved.
            ["ConnectionStrings:Redis"] = "localhost:1,abortConnect=false",
            ["Database:MigrateOnStartup"] = "true",
            ["Seed:Enabled"] = "true",
            ["Seed:Days"] = "1",
            ["Knowledge:PoliciesPath"] = _policiesPath,
        };

        foreach (var (key, value) in knowledgeSettings)
        {
            values[key] = value;
        }

        // Environment variables are added first, in-memory values after (the later one wins): OLLAMA_BASE_URL and
        // Ai__ChatModel can be supplied from outside, but the Knowledge settings under test are always the values here.
        var configuration = new ConfigurationBuilder().AddEnvironmentVariables().AddInMemoryCollection(values).Build();

        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddLogging();
        services.AddInstallersFromAssemblies(configuration, ApplicationAssembly.Instance, InfrastructureAssembly.Instance, AiAssembly.Instance);

        // A cache is placed in front of the real embedding client (decorator): the registration is removed and its wrapped version is added.
        var registration = services.Last(descriptor => descriptor.ServiceType == typeof(IEmbeddingGenerator<string, Embedding<float>>));
        services.Remove(registration);
        services.AddSingleton<IEmbeddingGenerator<string, Embedding<float>>>(provider => new CachingEmbeddingGenerator(
            (IEmbeddingGenerator<string, Embedding<float>>)registration.ImplementationFactory!(provider),
            _embeddingCache));

        configure?.Invoke(services);

        return services.BuildServiceProvider(validateScopes: true);
    }

    public async ValueTask DisposeAsync() => await _sqlServer.DisposeAsync();
}
