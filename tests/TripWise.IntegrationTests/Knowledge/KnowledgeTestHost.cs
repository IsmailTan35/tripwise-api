using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TripWise.Infrastructure.Persistence;
using TripWise.IntegrationTests.Infrastructure;

namespace TripWise.IntegrationTests.Knowledge;

/// <summary>
/// Harness of the knowledge (RAG) tests. Uses the containers of the shared <see cref="TripWiseApiFactory"/> but
/// rebuilds the application with test-specific settings: the policy folder is a temporary copy (the test may modify the files)
/// and the model clients are fake by default.
/// </summary>
internal sealed class KnowledgeTestHost : IAsyncDisposable
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly TripWiseApiFactory _factory;

    /// <param name="settings">Extra configuration (e.g. <c>Knowledge:HybridSearch</c>).</param>
    /// <param name="useFakeModels">If false, the real Ollama clients stay (server-down and live Ollama tests).</param>
    /// <param name="useRealCorpus">If true, the docs/policies folder in the repository is used instead of the temporary copy.</param>
    public KnowledgeTestHost(
        TripWiseApiFactory factory,
        IReadOnlyDictionary<string, string>? settings = null,
        bool useFakeModels = true,
        bool useRealCorpus = false)
    {
        _factory = factory;
        PoliciesDirectory = useRealCorpus ? RealPoliciesDirectory : CopyCorpusToTemp();
        IsTemporaryCorpus = !useRealCorpus;

        // WithWebHostBuilder: adds test-specific settings on top of the same factory's settings and builds a new application instance.
        App = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Knowledge:PoliciesPath", PoliciesDirectory);

            foreach (var (key, value) in settings ?? new Dictionary<string, string>())
            {
                builder.UseSetting(key, value);
            }

            if (useFakeModels)
            {
                builder.ConfigureTestServices(services =>
                {
                    services.RemoveAll<IEmbeddingGenerator<string, Embedding<float>>>();
                    services.RemoveAll<IChatClient>();
                    services.AddSingleton<IEmbeddingGenerator<string, Embedding<float>>>(Embedder);
                    services.AddSingleton<IChatClient>(Chat);
                });
            }
        });
    }

    public static string RealPoliciesDirectory { get; } = Path.Combine(FindRepositoryRoot(), "docs", "policies");

    public WebApplicationFactory<Program> App { get; }

    public FakeEmbeddingGenerator Embedder { get; } = new();

    public FakeChatClient Chat { get; } = new();

    public string PoliciesDirectory { get; }

    private bool IsTemporaryCorpus { get; }

    public HttpClient Anonymous() => App.CreateClient();

    public HttpClient ClientAs(string role)
    {
        var client = App.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _factory.Jwt.Create(Guid.NewGuid(), [role]));
        return client;
    }

    public string PathOf(string fileName) => Path.Combine(PoliciesDirectory, fileName);

    public async Task<T> QueryAsync<T>(Func<TripWiseDbContext, Task<T>> query)
    {
        await using var scope = App.Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<TripWiseDbContext>());
    }

    /// <summary>Empties the knowledge tables; the chunks are deleted through the cascade on the foreign key.</summary>
    public static async Task ClearKnowledgeAsync(TripWiseApiFactory factory)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TripWiseDbContext>();
        await db.KnowledgeDocuments.ExecuteDeleteAsync(TestContext.Current.CancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        await App.DisposeAsync();

        if (IsTemporaryCorpus && Directory.Exists(PoliciesDirectory))
        {
            Directory.Delete(PoliciesDirectory, recursive: true);
        }
    }

    private static string CopyCorpusToTemp()
    {
        var target = Path.Combine(Path.GetTempPath(), $"tripwise-policies-{Guid.NewGuid():N}");
        Directory.CreateDirectory(target);

        foreach (var file in Directory.EnumerateFiles(RealPoliciesDirectory, "*.md"))
        {
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)));
        }

        return target;
    }

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "TripWise.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("Depo kökü (TripWise.slnx) bulunamadı.");
    }
}
