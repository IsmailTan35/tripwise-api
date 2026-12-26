using System.Collections.Concurrent;
using Microsoft.Extensions.AI;

namespace TripWise.Eval;

/// <summary>
/// Aynı metni iki kez gömmemek için bellek içi önbellek. Ayar karşılaştırmasında aynı 49 soru her ayar için yeniden
/// sorulur; soru vektörü değişmediği için Ollama'ya (RagLLM ile ortak sunucu) yalnızca bir kez gidilir.
/// </summary>
internal sealed class CachingEmbeddingGenerator(
    IEmbeddingGenerator<string, Embedding<float>> inner,
    ConcurrentDictionary<string, Embedding<float>> cache) : DelegatingEmbeddingGenerator<string, Embedding<float>>(inner)
{
    /// <summary>Tek metinlik (soru) çağrıların gerçekten modele giden süreleri; gecikme tablosu bunu kullanır.</summary>
    public static ConcurrentBag<long> QuestionEmbeddingMs { get; } = [];

    public override async Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
        IEnumerable<string> values,
        EmbeddingGenerationOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var texts = values.ToList();
        var missing = texts.Where(text => !cache.ContainsKey(text)).Distinct().ToList();

        if (missing.Count > 0)
        {
            var started = System.Diagnostics.Stopwatch.GetTimestamp();
            var generated = await base.GenerateAsync(missing, options, cancellationToken);

            if (texts.Count == 1)
            {
                QuestionEmbeddingMs.Add((long)System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            }

            for (var i = 0; i < missing.Count; i++)
            {
                cache[missing[i]] = generated[i];
            }
        }

        return [.. texts.Select(text => cache[text])];
    }
}
