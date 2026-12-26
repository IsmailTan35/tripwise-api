using TripWise.Application.Common.Results;

namespace TripWise.Application.Features.Knowledge;

/// <summary>
/// Semantic search over the policy documents. Independent of HTTP: both the <c>/api/knowledge</c> endpoints and the
/// assistant's <c>search_policies</c> tool call it. Its implementation is in Infrastructure (SQL Server vector search).
/// </summary>
public interface IPolicySearch
{
    /// <summary>
    /// Returns the chunks closest to the question. Failures: unknown company (400), model server down (503).
    /// </summary>
    Task<Result<PolicySearchResult>> SearchAsync(PolicySearchQuery query, CancellationToken cancellationToken);
}

/// <param name="Question">The user's question (as is; typos are not corrected).</param>
/// <param name="Company">
/// Company slug (<c>poyraz</c>, <c>ege-yildizi</c>, <c>bozkir</c>). If given, only that company's and the platform's
/// (<c>tripwise</c>) documents are searched; if empty, all documents.
/// </param>
/// <param name="TopK">Number of chunks to return; if empty, <see cref="KnowledgeOptions.TopK"/>.</param>
public sealed record PolicySearchQuery(string Question, string? Company = null, int? TopK = null);

/// <param name="Hits">Chunks ordered from best to worst.</param>
/// <param name="BestSimilarity">Highest cosine similarity among the chunks that passed the filter; null if the corpus is empty.</param>
/// <param name="IsAnswerable">
/// Whether <see cref="BestSimilarity"/> passes the threshold (<see cref="KnowledgeOptions.MinSimilarity"/>). If <c>false</c>,
/// it must be assumed that the corpus has no answer to this question and no answer should be generated from the chunks.
/// </param>
/// <param name="EmbeddingMs">Time taken to embed the question.</param>
/// <param name="SearchMs">Time taken by the database search (and the fusion, if any).</param>
public sealed record PolicySearchResult(
    IReadOnlyList<PolicyChunkHit> Hits,
    double? BestSimilarity,
    bool IsAnswerable,
    long EmbeddingMs,
    long SearchMs);

/// <summary>A chunk that was found and its source. The source is cited as <see cref="FileName"/> + <see cref="Section"/>.</summary>
/// <param name="Content">Text of the chunk.</param>
/// <param name="FileName">File name of the document (e.g. <c>poyraz-bagaj.md</c>).</param>
/// <param name="DocumentTitle">The document's YAML <c>title</c> field.</param>
/// <param name="Section">The <c>##</c> section heading the chunk belongs to.</param>
/// <param name="Company">The document's company; <c>tripwise</c> for platform documents.</param>
/// <param name="Category">Document type (<c>refund</c>, <c>baggage</c>, <c>faq</c>, <c>booking</c>).</param>
/// <param name="Similarity">Cosine similarity between the question and the chunk (1 = identical).</param>
/// <param name="Score">Score used for ranking: the similarity in vector-only search, the RRF score in hybrid.</param>
public sealed record PolicyChunkHit(
    string Content,
    string FileName,
    string DocumentTitle,
    string Section,
    string Company,
    string? Category,
    double Similarity,
    double Score);
