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
    public override async Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
        IEnumerable<string> values,
        EmbeddingGenerationOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var texts = values.ToList();
        var missing = texts.Where(text => !cache.ContainsKey(text)).Distinct().ToList();

        if (missing.Count > 0)
        {
            var generated = await base.GenerateAsync(missing, options, cancellationToken);

            for (var i = 0; i < missing.Count; i++)
            {
                cache[missing[i]] = generated[i];
            }
        }

        return [.. texts.Select(text => cache[text])];
    }
}
