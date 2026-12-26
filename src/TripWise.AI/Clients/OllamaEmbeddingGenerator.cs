using Microsoft.Extensions.AI;

namespace TripWise.AI.Clients;

/// <summary>
/// Ollama gömme istemcisinin önündeki ince katman: altyapı hatalarını <c>AiUnavailableException</c>'a çevirir,
/// yapılandırılmışsa <c>keep_alive</c> ekler ve model adını <see cref="EmbeddingGeneratorMetadata"/> ile duyurur.
/// </summary>
// DelegatingEmbeddingGenerator: Microsoft.Extensions.AI'ın "ara katman" taban sınıfı; çağrıyı içteki üreticiye iletir.
internal sealed class OllamaEmbeddingGenerator(
    IEmbeddingGenerator<string, Embedding<float>> inner,
    Uri endpoint,
    string model,
    string? keepAlive) : DelegatingEmbeddingGenerator<string, Embedding<float>>(inner)
{
    private readonly EmbeddingGeneratorMetadata _metadata = new("ollama", endpoint, model);

    public override async Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
        IEnumerable<string> values,
        EmbeddingGenerationOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        if (keepAlive is not null)
        {
            options = options?.Clone() ?? new EmbeddingGenerationOptions();
            options.AdditionalProperties ??= [];
            options.AdditionalProperties.TryAdd("keep_alive", keepAlive);
        }

        try
        {
            return await base.GenerateAsync(values, options, cancellationToken);
        }
        catch (Exception exception) when (OllamaFailure.IsUnavailable(exception, cancellationToken))
        {
            throw OllamaFailure.Wrap(exception, "gömme", model);
        }
    }

    public override object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceKey is null && serviceType == typeof(EmbeddingGeneratorMetadata)
            ? _metadata
            : base.GetService(serviceType, serviceKey);
}
