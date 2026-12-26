using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TripWise.Application.Common.Security;
using TripWise.Application.Features.Assistant;
using TripWise.Infrastructure.Persistence;
using TripWise.IntegrationTests.Infrastructure;
using TripWise.IntegrationTests.Knowledge;
using TripWise.Tests.Shared;

namespace TripWise.IntegrationTests.Assistant;

/// <summary>
/// Asistan testlerinin düzeneği: gerçek API, gerçek SQL Server, gerçek araçlar; yalnızca model sahtedir
/// (<see cref="ScriptedChatClient"/>). Böylece "model şunu isterse sistem ne yapar" sorusu Ollama'sız ve
/// deterministik sınanır. <paramref name="useFakeModels"/> false ise gerçek Ollama kullanılır (canlı testler).
/// </summary>
internal sealed class AssistantTestHost : IAsyncDisposable
{
    public const string ChatUrl = "/api/assistant/chat";

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly TripWiseApiFactory _factory;

    public AssistantTestHost(TripWiseApiFactory factory, bool useFakeModels = true, IReadOnlyDictionary<string, string>? settings = null)
    {
        _factory = factory;

        App = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Knowledge:PoliciesPath", KnowledgeTestHost.RealPoliciesDirectory);

            foreach (var (key, value) in settings ?? new Dictionary<string, string>())
            {
                builder.UseSetting(key, value);
            }

            if (useFakeModels)
            {
                // Sahte gömmede ilgisiz soru 0, ilgili soru 0,3 üstü benzerlik verir; eşik ikisinin arasındadır.
                builder.UseSetting("Knowledge:MinSimilarity", "0.2");

                builder.ConfigureTestServices(services =>
                {
                    services.RemoveAll<IEmbeddingGenerator<string, Embedding<float>>>();
                    services.RemoveAll<IChatClient>();
                    services.AddSingleton<IEmbeddingGenerator<string, Embedding<float>>>(new FakeEmbeddingGenerator());
                    services.AddSingleton<IChatClient>(Model);
                });
            }
        });
    }

    public WebApplicationFactory<Program> App { get; }

    public ScriptedChatClient Model { get; } = new();

    public HttpClient Anonymous() => App.CreateClient();

    /// <summary>Konuşmalar kullanıcıya yabancı anahtarla bağlıdır; kimlik veritabanında var olan bir kullanıcınınki olmalıdır.</summary>
    public HttpClient ClientFor(Guid userId, string role = Roles.Passenger)
    {
        var client = App.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _factory.Jwt.Create(userId, [role]));
        return client;
    }

    public async Task<T> QueryAsync<T>(Func<TripWiseDbContext, Task<T>> query)
    {
        await using var scope = App.Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<TripWiseDbContext>());
    }

    public static async Task<AssistantChatResponse> ChatAsync(HttpClient client, string message, Guid? conversationId = null)
    {
        var response = await client.PostAsJsonAsync(ChatUrl, new { message, conversationId }, TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {body}");
        return JsonSerializer.Deserialize<AssistantChatResponse>(body, Json)!;
    }

    public async ValueTask DisposeAsync() => await App.DisposeAsync();
}
