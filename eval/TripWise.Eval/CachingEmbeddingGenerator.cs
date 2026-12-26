using System.Collections.Concurrent;
using Microsoft.Extensions.AI;

namespace TripWise.Eval;

/// <summary>
/// In-memory cache to avoid embedding the same text twice. In the configuration comparison the same 49 questions are asked
/// again for every configuration; since the question vector does not change, Ollama (a server shared with RagLLM) is hit only once.
/// </summary>
internal sealed class CachingEmbeddingGenerator(
    IEmbeddingGenerator<string, Embedding<float>> inner,
    ConcurrentDictionary<string, Embedding<float>> cache) : DelegatingEmbeddingGenerator<string, Embedding<float>>(inner)
{
    /// <summary>Durations of the single-text (question) calls that actually reached the model; the latency table uses this.</summary>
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
