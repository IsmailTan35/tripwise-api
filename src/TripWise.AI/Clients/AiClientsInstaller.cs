using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using OllamaSharp;
using TripWise.Application.Common.DependencyInjection;

namespace TripWise.AI.Clients;

/// <summary>
/// Model istemcilerinin kaydı. Uygulamanın geri kalanı yalnızca <c>Microsoft.Extensions.AI</c> arayüzlerini görür:
/// <see cref="IEmbeddingGenerator{TInput,TEmbedding}"/> ve <see cref="IChatClient"/>. Sağlayıcı (Ollama) yalnızca
/// bu dosyada bilinir; değiştirmek ya da testte sahtesini vermek için bu iki kaydı değiştirmek yeterlidir.
/// </summary>
/// <remarks>
/// İstemciler tembel (lazy) kurulur ve kurulurken ağa çıkmaz: Ollama kapalıyken de API açılır, hata ancak ilk
/// model çağrısında <c>AiUnavailableException</c> olarak görünür.
/// </remarks>
internal sealed class AiClientsInstaller : IServiceInstaller
{
    public void Install(IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<AiOptions>()
            .BindConfiguration(AiOptions.SectionName)
            .Configure<IConfiguration>((options, config) =>
            {
                // OLLAMA_BASE_URL ortam değişkeni verilmişse bölümdeki değerin önüne geçer.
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

            // OllamaApiClient hem IChatClient hem IEmbeddingGenerator uygular; ikinci parametre varsayılan modeldir.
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
        // Uygulama ömrü boyunca yaşayan tek istemci; bağlantı havuzu DNS değişikliklerini görsün diye
        // bağlantılar belirli aralıkla yenilenir (IHttpClientFactory'nin yaptığı iş).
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
