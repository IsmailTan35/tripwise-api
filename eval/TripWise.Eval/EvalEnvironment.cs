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
/// Değerlendirmenin çalıştığı ortam: Testcontainers ile başlatılan geçici bir SQL Server 2025 (compose yığınındaki
/// veritabanına dokunulmaz) ve uygulamanın gerçek servisleri. Her ayar denemesi için aynı veritabanına bağlı yeni
/// bir servis kabı kurulur; böylece ayarlar uygulamadaki gibi yapılandırmadan okunur, kod içinde özel yol açılmaz.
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

    /// <summary>İmajda tam metin araması (CONTAINSTABLE/FREETEXTTABLE) kurulu mu.</summary>
    public bool FullTextInstalled { get; private set; }

    private string ConnectionString =>
        new SqlConnectionStringBuilder(_sqlServer.GetConnectionString()) { InitialCatalog = DatabaseName }.ConnectionString;

    public static async Task<EvalEnvironment> StartAsync(string policiesPath, CancellationToken cancellationToken)
    {
        var environment = new EvalEnvironment(policiesPath);
        await environment._sqlServer.StartAsync(cancellationToken);

        // Migration'lar ve firmalar (belgelerin firma yabancı anahtarı için) uygulamanın kendi başlatıcısıyla gelir.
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
    /// Asistan değerlendirmesi için servis kabı: uygulamanın varsayılan RAG ve asistan ayarları (ölçülen, gerçekte
    /// çalışan yapılandırmadır), HTTP yerine sabit bir oturum sahibi ve Redis kilidi yerine boş bir kilit.
    /// </summary>
    public ServiceProvider BuildAssistantServices(int seedDays) =>
        BuildServices(
            new Dictionary<string, string?>
            {
                ["Seed:Days"] = seedDays.ToString(System.Globalization.CultureInfo.InvariantCulture),

                // Tohumlayıcı parolasız kullanıcı oluşturmaz. Kimse bu kullanıcıyla giriş yapmayacağı için parola
                // koşuya özel ve rastgeledir; veritabanı da koşu bitince silinir.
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

                // Asistanın uyarıları (ör. çıktı denetiminin engellediği cevap) konsola düşer: rapordaki "neden
                // değiştirildi" sorusu ancak modelin asıl cevabı görülerek yanıtlanır.
                services.AddSingleton<Microsoft.Extensions.Logging.ILoggerProvider, AssistantWarningLogger>();
            });

    /// <summary>Verilen "Knowledge:*" ayarlarıyla, aynı veritabanına bağlı bir servis kabı kurar.</summary>
    public ServiceProvider BuildServices(IReadOnlyDictionary<string, string?> knowledgeSettings, Action<IServiceCollection>? configure = null)
    {
        var values = new Dictionary<string, string?>
        {
            ["ConnectionStrings:SqlServer"] = ConnectionString,

            // Redis değerlendirmede kullanılmaz; bağlantı ancak servis çözülürse kurulur.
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

        // Ortam değişkenleri önce, bellek içi değerler sonra eklenir (sonra eklenen kazanır): OLLAMA_BASE_URL ve
        // Ai__ChatModel dışarıdan verilebilir, ama denenen Knowledge ayarları her zaman buradaki değerlerdir.
        var configuration = new ConfigurationBuilder().AddEnvironmentVariables().AddInMemoryCollection(values).Build();

        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddLogging();
        services.AddInstallersFromAssemblies(configuration, ApplicationAssembly.Instance, InfrastructureAssembly.Instance, AiAssembly.Instance);

        // Gerçek gömme istemcisinin önüne önbellek konur (dekoratör): kayıt çıkarılır, sarmalanmış hâli eklenir.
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
