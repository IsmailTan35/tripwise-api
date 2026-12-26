using Microsoft.Extensions.AI;
using TripWise.Application.Features.Knowledge;
using TripWise.Domain.Knowledge;

namespace TripWise.IntegrationTests.Knowledge;

/// <summary>
/// Ollama gerektirmeyen, deterministik gömme üreticisi: metnin terimlerini 1024 boyutlu bir "kelime torbası"
/// vektörüne dağıtır. Ortak kelimesi çok olan iki metnin kosinüs benzerliği yüksek, hiç ortak kelimesi olmayanların
/// sıfırdır; böylece arama ve eşik davranışı gerçek modele ihtiyaç duymadan (CI'da da) sınanabilir.
/// </summary>
internal sealed class FakeEmbeddingGenerator : IEmbeddingGenerator<string, Embedding<float>>
{
    public const string ModelId = "fake-bag-of-words";

    private readonly List<string> _texts = [];

    /// <summary>Şimdiye kadar gömülen tüm metinler (içe aktarmanın neyi yeniden gömdüğünü saymak için).</summary>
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

        // Hiç terim yoksa sıfır vektör çıkmasın (kosinüs uzaklığı tanımsız olurdu): son boyut ayrılmıştır.
        if (!vector.Any(component => component != 0f))
        {
            vector[^1] = 1f;
        }

        return vector;
    }

    /// <summary>FNV-1a: string.GetHashCode her süreçte farklı sonuç verir, bu ise her zaman aynıdır.</summary>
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
