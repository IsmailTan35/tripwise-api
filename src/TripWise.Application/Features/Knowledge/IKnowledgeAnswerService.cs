using TripWise.Application.Common.Results;

namespace TripWise.Application.Features.Knowledge;

/// <summary>Generates an answer to the question based on the policy chunks found (RAG). Its implementation is in TripWise.AI.</summary>
public interface IKnowledgeAnswerService
{
    Task<Result<KnowledgeAnswer>> AskAsync(AskKnowledgeRequest request, CancellationToken cancellationToken);
}

/// <summary>Body of <c>POST /api/knowledge/ask</c>.</summary>
public sealed class AskKnowledgeRequest
{
    public string Question { get; set; } = string.Empty;

    /// <summary>Optional company slug: <c>poyraz</c>, <c>ege-yildizi</c>, <c>bozkir</c>.</summary>
    public string? Company { get; set; }
}

/// <param name="Answer">Answer text; if <see cref="Answered"/> is false, text saying the information is not in the documents.</param>
/// <param name="Answered">Whether an answer was found in the corpus. If false, <see cref="Sources"/> is empty.</param>
/// <param name="Sources">The sections the answer is based on (duplicates removed).</param>
/// <param name="Diagnostics">For measurement and debugging: similarity, model, durations.</param>
public sealed record KnowledgeAnswer(
    string Answer,
    bool Answered,
    IReadOnlyList<KnowledgeSource> Sources,
    KnowledgeAnswerDiagnostics Diagnostics);

public sealed record KnowledgeSource(string FileName, string DocumentTitle, string Section, string Company);

/// <param name="RefusedBy">If no answer was given, which gate stopped it: <c>threshold</c> (similarity threshold) or <c>model</c> (prompt rule).</param>
public sealed record KnowledgeAnswerDiagnostics(
    double? BestSimilarity,
    int RetrievedChunks,
    string? Model,
    long EmbeddingMs,
    long SearchMs,
    long GenerationMs,
    string? RefusedBy);
