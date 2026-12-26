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
/// Bilgi (RAG) testlerinin düzeneği. Ortak <see cref="TripWiseApiFactory"/>'nin konteynerlerini kullanır ama
/// uygulamayı teste özel ayarlarla yeniden kurar: politika klasörü geçici bir kopyadır (test dosyaları değiştirebilir)
/// ve model istemcileri varsayılan olarak sahtedir.
/// </summary>
internal sealed class KnowledgeTestHost : IAsyncDisposable
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly TripWiseApiFactory _factory;

    /// <param name="settings">Ek yapılandırma (ör. <c>Knowledge:HybridSearch</c>).</param>
    /// <param name="useFakeModels">false ise gerçek Ollama istemcileri kalır (kapalı sunucu ve canlı Ollama testleri).</param>
    /// <param name="useRealCorpus">true ise geçici kopya yerine depodaki docs/policies klasörü kullanılır.</param>
    public KnowledgeTestHost(
        TripWiseApiFactory factory,
        IReadOnlyDictionary<string, string>? settings = null,
        bool useFakeModels = true,
        bool useRealCorpus = false)
    {
        _factory = factory;
        PoliciesDirectory = useRealCorpus ? RealPoliciesDirectory : CopyCorpusToTemp();
        IsTemporaryCorpus = !useRealCorpus;

        // WithWebHostBuilder: aynı fabrikanın ayarlarının üstüne teste özel ayar ekleyip yeni bir uygulama örneği kurar.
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

    /// <summary>Bilgi tablolarını boşaltır; parçalar yabancı anahtardaki cascade ile silinir.</summary>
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
