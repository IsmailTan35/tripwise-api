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
/// RAG'in "üretme" yarısı: arama servisinin bulduğu parçaları modele verir, yapılandırılmış cevabı çözer ve
/// kullanılan kaynakları döner. "Bilmiyorum" iki kapıyla sağlanır: (1) benzerlik eşiği geçilmezse model hiç
/// çağrılmaz, (2) model parçalarda cevap bulamazsa <c>answerable=false</c> döner; ikisinde de kaynak listesi boştur.
/// </summary>
internal sealed partial class KnowledgeAnswerService(
    IPolicySearch search,
    IChatClient chat,
    IOptions<KnowledgeOptions> options,
    ILogger<KnowledgeAnswerService> logger) : IKnowledgeAnswerService
{
    /// <summary>Model, kaynak numarası vermeden cevapladıysa kaynak olarak gösterilecek en iyi parça sayısı.</summary>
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

        // 1. kapı: en iyi parça bile soruya yeterince benzemiyorsa derlemde cevap yoktur.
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
                    // Sıcaklık 0: aynı soruya aynı cevap; olgu aktarımında yaratıcılık istenmez.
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

        // 2. kapı: model, parçalarda cevap bulamadığını söyledi.
        if (!reply.Answerable)
        {
            // Modelin kendi reddetme cümlesi kullanılmaz: ölçümde "answerable" gibi anlamsız metinler ve kaynaktan
            // alıntı içeren yarım cevaplar görüldü. Sabit metin, reddedilen cevabın hiçbir olgu taşımamasını sağlar.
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
    /// Modelin verdiği kaynak numaralarını (1'den başlar) bölümlere çevirir. Geçersiz numaralar atılır, aynı bölümün
    /// iki parçası tek kaynak olur. Model hiç geçerli numara vermediyse en iyi parçalar kaynak sayılır: cevap o
    /// parçalardan üretildi ve kaynaksız cevap göstermek, yanlış kaynak göstermekten daha kötü.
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
    /// Küçük model, istenmese de cevap metnine "[1]" ya da "sources: [1]" yazabiliyor. Kaynaklar yapısal alanda
    /// döndüğü için bu işaretler metinden ayıklanır.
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
