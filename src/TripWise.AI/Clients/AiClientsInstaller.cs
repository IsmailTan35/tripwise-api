using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using OllamaSharp;
using TripWise.Application.Common.DependencyInjection;

namespace TripWise.AI.Clients;

/// <summary>
/// Registration of the model clients. The rest of the application sees only the <c>Microsoft.Extensions.AI</c> interfaces:
/// <see cref="IEmbeddingGenerator{TInput,TEmbedding}"/> and <see cref="IChatClient"/>. The provider (Ollama) is known only
/// in this file; to swap it or supply a fake in tests, changing these two registrations is enough.
/// </summary>
/// <remarks>
/// The clients are built lazily and do not touch the network while being built: the API starts even when Ollama is down, and the error
/// only shows up on the first model call as <c>AiUnavailableException</c>.
/// </remarks>
internal sealed class AiClientsInstaller : IServiceInstaller
{
    public void Install(IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<AiOptions>()
            .BindConfiguration(AiOptions.SectionName)
            .Configure<IConfiguration>((options, config) =>
            {
                // If the OLLAMA_BASE_URL environment variable is set it takes precedence over the value in the section.
                var fromEnvironment = config[AiOptions.OllamaBaseUrlKey];

                if (!string.IsNullOrWhiteSpace(fromEnvironment))
                {
                    options.OllamaBaseUrl = fromEnvironment;
                }
            })
            .Validate(
                options => Uri.TryCreate(options.OllamaBaseUrl, UriKind.Absolute, out _),
                "OLLAMA_BASE_URL (ya da Ai:OllamaBaseUrl) geçerli bir adres olmalıdır, ör. http://localhost:11434");

        services.AddSingleton<IEmbeddingGenerator<string, Embedding<float>>>(provider =>
        {
            var options = provider.GetRequiredService<IOptions<AiOptions>>().Value;
            var endpoint = new Uri(options.OllamaBaseUrl);
            var http = CreateHttpClient(endpoint, options.ConnectTimeoutSeconds, options.EmbeddingTimeoutSeconds);

            // OllamaApiClient implements both IChatClient and IEmbeddingGenerator; the second parameter is the default model.
            return new OllamaEmbeddingGenerator(new OllamaApiClient(http, options.EmbeddingModel), endpoint, options.EmbeddingModel, options.KeepAlive);
        });

        services.AddSingleton<IChatClient>(provider =>
        {
            var options = provider.GetRequiredService<IOptions<AiOptions>>().Value;
            var endpoint = new Uri(options.OllamaBaseUrl);
            var http = CreateHttpClient(endpoint, options.ConnectTimeoutSeconds, options.ChatTimeoutSeconds);

            return new OllamaChatClient(new OllamaApiClient(http, options.ChatModel), endpoint, options.ChatModel, options.KeepAlive);
        });
    }

    private static HttpClient CreateHttpClient(Uri endpoint, int connectTimeoutSeconds, int timeoutSeconds)
    {
        // A single client that lives for the application's lifetime; so that the connection pool sees DNS changes,
        // connections are refreshed at a fixed interval (the job IHttpClientFactory does).
        var handler = new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromSeconds(connectTimeoutSeconds),
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        };

        return new HttpClient(handler, disposeHandler: true)
        {
            BaseAddress = endpoint,
            Timeout = TimeSpan.FromSeconds(timeoutSeconds),
        };
    }
}
