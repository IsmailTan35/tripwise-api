using System.Data;
using System.Diagnostics;
using Microsoft.Data.SqlClient;
using Microsoft.Data.SqlTypes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TripWise.Application.Common.Ai;
using TripWise.Application.Common.Results;
using TripWise.Application.Features.Knowledge;
using TripWise.Infrastructure.Persistence;

namespace TripWise.Infrastructure.Knowledge;

/// <summary>
/// Policy search: the question is embedded and the nearest chunks are found in SQL Server with <c>VECTOR_DISTANCE</c>.
/// </summary>
/// <remarks>
/// The search is an exact search: the query vector is compared with every chunk that passes the filter. On a corpus
/// of about 60 chunks this takes a few milliseconds and the result is exact; an approximate nearest neighbour index
/// (DiskANN, <c>VECTOR_SEARCH</c>) only makes sense at hundreds of thousands of rows and trades away some recall.
/// </remarks>
internal sealed partial class SqlPolicySearch(
    TripWiseDbContext db,
    IEmbeddingGenerator<string, Embedding<float>> embedder,
    IOptions<KnowledgeOptions> options,
    ILogger<SqlPolicySearch> logger) : IPolicySearch
{
    // Company filter: if a company is given, that company's documents + the platform documents (CompanyId empty).
    // If "tripwise" is given, no company slug matches and only the platform documents remain.
    // All values are parameters; there is no string concatenation (SQL injection is not possible).
    private const string SearchSql =
        """
        SELECT TOP (@take)
               c.Content,
               c.Section,
               d.SourcePath,
               d.Title,
               d.Category,
               co.Slug AS CompanySlug,
               VECTOR_DISTANCE('cosine', c.Embedding, @query) AS Distance
        FROM KnowledgeChunks AS c
        INNER JOIN KnowledgeDocuments AS d ON d.Id = c.DocumentId
        LEFT JOIN Companies AS co ON co.Id = d.CompanyId
        WHERE @company IS NULL OR d.CompanyId IS NULL OR co.Slug = @company
        ORDER BY Distance, d.SourcePath, c.Ordinal
        """;

    public async Task<Result<PolicySearchResult>> SearchAsync(PolicySearchQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var settings = options.Value;
        var topK = query.TopK ?? settings.TopK;
        var company = string.IsNullOrWhiteSpace(query.Company) ? null : query.Company.Trim().ToLowerInvariant();

        if (company is not null
            && company != PolicyDocumentParser.PlatformCompany
            && !await db.Companies.AsNoTracking().AnyAsync(c => c.Slug == company, cancellationToken))
        {
            return KnowledgeErrors.UnknownCompany(query.Company!);
        }

        ReadOnlyMemory<float> vector;
        var embedStarted = Stopwatch.GetTimestamp();

        try
        {
            vector = await embedder.GenerateVectorAsync(query.Question, cancellationToken: cancellationToken);
        }
        catch (AiUnavailableException exception)
        {
            LogAiUnavailable(logger, exception);
            return KnowledgeErrors.AiUnavailable();
        }

        var embeddingMs = (long)Stopwatch.GetElapsedTime(embedStarted).TotalMilliseconds;
        var searchStarted = Stopwatch.GetTimestamp();

        // In vector-only search the database returns exactly topK rows. In hybrid mode the lexical score is computed in
        // memory, so all chunks passing the filter are fetched (the corpus is small; if it grew, this step would move to a full-text index).
        var take = settings.HybridSearch ? int.MaxValue : topK;

        var rows = await db.Database
            .SqlQueryRaw<ChunkRow>(
                SearchSql,
                new SqlParameter("@take", SqlDbType.Int) { Value = take },
                new SqlParameter("@query", new SqlVector<float>(vector)),
                new SqlParameter("@company", SqlDbType.NVarChar, 100) { Value = (object?)company ?? DBNull.Value })
            .ToListAsync(cancellationToken);

        // Rows arrive ordered by distance, so the first row is the most similar chunk.
        double? bestSimilarity = rows.Count > 0 ? RetrievalGate.ToSimilarity(rows[0].Distance) : null;

        var hits = settings.HybridSearch
            ? FuseWithLexical(query.Question, rows, settings, topK)
            : [.. rows.Select(row => ToHit(row, RetrievalGate.ToSimilarity(row.Distance)))];

        var searchMs = (long)Stopwatch.GetElapsedTime(searchStarted).TotalMilliseconds;

        return new PolicySearchResult(
            hits,
            bestSimilarity,
            RetrievalGate.IsAnswerable(bestSimilarity, settings.MinSimilarity),
            embeddingMs,
            searchMs);
    }

    /// <summary>Combines the vector ranking with the BM25 lexical ranking using RRF.</summary>
    internal static List<PolicyChunkHit> FuseWithLexical(string question, List<ChunkRow> rowsByDistance, KnowledgeOptions settings, int topK)
    {
        var vectorRanking = Enumerable.Range(0, Math.Min(settings.CandidateCount, rowsByDistance.Count)).ToList();

        // The document and section titles also count towards the lexical score: the company name often appears only in the title.
        var lexicalScores = Bm25Scorer.Score(question, [.. rowsByDistance.Select(row => $"{row.Title} {row.Section} {row.Content}")]);

        var lexicalRanking = Enumerable.Range(0, rowsByDistance.Count)
            .Where(index => lexicalScores[index] > 0)
            .OrderByDescending(index => lexicalScores[index])
            .ThenBy(index => index)
            .Take(settings.CandidateCount)
            .ToList();

        return [.. ReciprocalRankFusion.Fuse<int>([vectorRanking, lexicalRanking], settings.RrfK)
            .Take(topK)
            .Select(fused => ToHit(rowsByDistance[fused.Item], fused.Score))];
    }

    private static PolicyChunkHit ToHit(ChunkRow row, double score) => new(
        row.Content,
        row.SourcePath,
        row.Title,
        row.Section ?? row.Title,
        row.CompanySlug ?? PolicyDocumentParser.PlatformCompany,
        row.Category,
        RetrievalGate.ToSimilarity(row.Distance),
        score);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Politika araması yapılamadı: gömme modeline ulaşılamadı.")]
    private static partial void LogAiUnavailable(ILogger logger, Exception exception);

    /// <summary>A row of the raw SQL result; property names match the column names in the query.</summary>
    internal sealed record ChunkRow(
        string Content,
        string? Section,
        string SourcePath,
        string Title,
        string? Category,
        string? CompanySlug,
        double Distance);
}
