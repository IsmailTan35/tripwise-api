using Microsoft.Extensions.AI;
using TripWise.Application.Features.Knowledge;
using TripWise.Domain.Knowledge;

namespace TripWise.IntegrationTests.Knowledge;

/// <summary>
/// Deterministic embedding generator that does not need Ollama: it spreads the text's terms over a 1024-dimensional
/// "bag of words" vector. Two texts with many common words have a high cosine similarity, texts with no common words
/// have zero; so search and threshold behavior can be tested without the real model (in CI too).
/// </summary>
internal sealed class FakeEmbeddingGenerator : IEmbeddingGenerator<string, Embedding<float>>
{
    public const string ModelId = "fake-bag-of-words";

    private readonly List<string> _texts = [];

    /// <summary>All texts embedded so far (to count what the ingestion re-embedded).</summary>
    public IReadOnlyList<string> EmbeddedTexts => _texts;

    public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
        IEnumerable<string> values,
        EmbeddingGenerationOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var embeddings = new GeneratedEmbeddings<Embedding<float>>();

        foreach (var value in values)
        {
            _texts.Add(value);
            embeddings.Add(new Embedding<float>(Embed(value)) { ModelId = ModelId });
        }

        return Task.FromResult(embeddings);
    }

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceType == typeof(EmbeddingGeneratorMetadata) ? new EmbeddingGeneratorMetadata("fake", null, ModelId) : null;

    public void Dispose()
    {
    }

    public static float[] Embed(string text)
    {
        var vector = new float[KnowledgeChunk.EmbeddingDimensions];

        foreach (var token in TurkishTextTokenizer.Tokenize(text))
        {
            vector[StableHash(token) % (KnowledgeChunk.EmbeddingDimensions - 1)] += 1f;
        }

        // Avoid a zero vector when there are no terms (cosine distance would be undefined): the last dimension is reserved.
        if (!vector.Any(component => component != 0f))
        {
            vector[^1] = 1f;
        }

        return vector;
    }

    /// <summary>FNV-1a: string.GetHashCode gives a different result in every process, whereas this is always the same.</summary>
    private static uint StableHash(string token)
    {
        var hash = 2166136261u;

        foreach (var c in token)
        {
            hash = (hash ^ c) * 16777619u;
        }

        return hash;
    }
}
