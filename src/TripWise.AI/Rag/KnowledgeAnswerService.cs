using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TripWise.Application.Common.Ai;
using TripWise.Application.Common.Results;
using TripWise.Application.Features.Knowledge;

namespace TripWise.AI.Rag;

/// <summary>
/// The "generation" half of RAG: gives the chunks found by the search service to the model, parses the structured answer and
/// returns the sources used. "I don't know" is ensured by two gates: (1) if the similarity threshold is not met the model is never
/// called, (2) if the model finds no answer in the chunks it returns <c>answerable=false</c>; in both cases the source list is empty.
/// </summary>
internal sealed partial class KnowledgeAnswerService(
    IPolicySearch search,
    IChatClient chat,
    IOptions<KnowledgeOptions> options,
    ILogger<KnowledgeAnswerService> logger) : IKnowledgeAnswerService
{
    /// <summary>Number of top chunks to show as sources when the model answered without giving source numbers.</summary>
    private const int FallbackSourceCount = 2;

    private static readonly ChatResponseFormat ReplyFormat = ChatResponseFormat.ForJsonSchema(
        RagModelReply.Schema,
        "policy_answer",
        "Politika sorusunun kaynaklara dayalı cevabı");

    public async Task<Result<KnowledgeAnswer>> AskAsync(AskKnowledgeRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var settings = options.Value;
        var question = request.Question.Trim();
        var contextSize = Math.Min(settings.AnswerContextChunks, settings.TopK);

        var found = await search.SearchAsync(new PolicySearchQuery(question, request.Company, contextSize), cancellationToken);

        if (found.IsFailure)
        {
            return found.Error;
        }

        var retrieval = found.Value;

        // Gate 1: if even the best chunk is not similar enough to the question, the corpus has no answer.
        if (!retrieval.IsAnswerable || retrieval.Hits.Count == 0)
        {
            return Refusal(RefusalMessages.For(question), retrieval, model: null, generationMs: 0, refusedBy: "threshold");
        }

        var started = Stopwatch.GetTimestamp();
        ChatResponse response;

        try
        {
            response = await chat.GetResponseAsync(
                RagPrompt.Build(question, retrieval.Hits),
                new ChatOptions
                {
                    // Temperature 0: same answer to the same question; creativity is not wanted when relaying facts.
                    Temperature = 0,
                    MaxOutputTokens = 400,
                    ResponseFormat = ReplyFormat,
                },
                cancellationToken);
        }
        catch (AiUnavailableException exception)
        {
            LogAiUnavailable(logger, exception);
            return KnowledgeErrors.AiUnavailable();
        }

        var generationMs = (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        var reply = RagModelReply.TryParse(response.Text);

        if (reply is null)
        {
            LogInvalidReply(logger, response.Text);
            return KnowledgeErrors.InvalidModelReply();
        }

        // Gate 2: the model said it could not find an answer in the chunks.
        if (!reply.Answerable)
        {
            // The model's own refusal sentence is not used: the measurement showed meaningless texts such as "answerable" and
            // half answers quoting the source. The fixed text ensures that a refused answer carries no facts.
            return Refusal(RefusalMessages.For(question), retrieval, response.ModelId, generationMs, refusedBy: "model");
        }

        return new KnowledgeAnswer(
            StripCitationMarkers(reply.Answer!),
            Answered: true,
            SelectSources(reply.Sources, retrieval.Hits),
            new KnowledgeAnswerDiagnostics(
                retrieval.BestSimilarity,
                retrieval.Hits.Count,
                response.ModelId,
                retrieval.EmbeddingMs,
                retrieval.SearchMs,
                generationMs,
                RefusedBy: null));
    }

    /// <summary>
    /// Maps the source numbers given by the model (starting at 1) to sections. Invalid numbers are dropped, two chunks of
    /// the same section become one source. If the model gave no valid number at all, the top chunks count as sources: the answer was
    /// generated from those chunks, and showing an answer without sources is worse than showing a wrong source.
    /// </summary>
    internal static IReadOnlyList<KnowledgeSource> SelectSources(IReadOnlyList<int>? cited, IReadOnlyList<PolicyChunkHit> hits)
    {
        var selected = (cited ?? [])
            .Where(number => number >= 1 && number <= hits.Count)
            .Distinct()
            .Select(number => hits[number - 1])
            .ToList();

        if (selected.Count == 0)
        {
            selected = [.. hits.Take(FallbackSourceCount)];
        }

        return [.. selected
            .Select(hit => new KnowledgeSource(hit.FileName, hit.DocumentTitle, hit.Section, hit.Company))
            .Distinct()];
    }

    /// <summary>
    /// The small model may write "[1]" or "sources: [1]" into the answer text even when not asked to. Since the sources are
    /// returned in the structured field, these markers are stripped from the text.
    /// </summary>
    internal static string StripCitationMarkers(string answer)
    {
        var cleaned = SourcesSuffix().Replace(answer, string.Empty);
        cleaned = CitationMarker().Replace(cleaned, string.Empty);
        cleaned = SpaceBeforePunctuation().Replace(cleaned, "$1");

        return MultipleSpaces().Replace(cleaned, " ").Trim();
    }

    [GeneratedRegex(@"\s*\(?\b(sources|kaynaklar|kaynak)\s*:\s*\[[\d,\s]*\]\)?\s*\.?\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SourcesSuffix();

    [GeneratedRegex(@"\s*\[\d+(\s*,\s*\d+)*\]")]
    private static partial Regex CitationMarker();

    [GeneratedRegex(@"\s+([.,;:!?])")]
    private static partial Regex SpaceBeforePunctuation();

    [GeneratedRegex(@" {2,}")]
    private static partial Regex MultipleSpaces();

    private static KnowledgeAnswer Refusal(string message, PolicySearchResult retrieval, string? model, long generationMs, string refusedBy) =>
        new(
            message,
            Answered: false,
            Sources: [],
            new KnowledgeAnswerDiagnostics(
                retrieval.BestSimilarity,
                retrieval.Hits.Count,
                model,
                retrieval.EmbeddingMs,
                retrieval.SearchMs,
                generationMs,
                refusedBy));

    [LoggerMessage(Level = LogLevel.Warning, Message = "Cevap üretilemedi: sohbet modeline ulaşılamadı.")]
    private static partial void LogAiUnavailable(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Model beklenen JSON biçiminde cevap vermedi: {Reply}")]
    private static partial void LogInvalidReply(ILogger logger, string? reply);
}
