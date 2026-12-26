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
/// Harness of the assistant tests: real API, real SQL Server, real tools; only the model is fake
/// (<see cref="ScriptedChatClient"/>). That way the question "what does the system do if the model asks for this" is tested
/// without Ollama and deterministically. If <paramref name="useFakeModels"/> is false, real Ollama is used (live tests).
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
                // With the fake embedding an unrelated question gives a similarity of 0 and a related one above 0.3; the threshold sits between the two.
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

    /// <summary>Conversations are tied to the user by a foreign key; the id must belong to a user that exists in the database.</summary>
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
