using Microsoft.Extensions.AI;

namespace TripWise.AI.Clients;

/// <summary>
/// Thin layer in front of the Ollama embedding client: converts infrastructure errors to <c>AiUnavailableException</c>,
/// adds <c>keep_alive</c> if configured and exposes the model name through <see cref="EmbeddingGeneratorMetadata"/>.
/// </summary>
// DelegatingEmbeddingGenerator: the "middleware" base class of Microsoft.Extensions.AI; forwards the call to the inner generator.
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
