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
/// Politika araması: soru gömülür, SQL Server'da <c>VECTOR_DISTANCE</c> ile en yakın parçalar bulunur.
/// </summary>
/// <remarks>
/// Arama "tam" (exact) aramadır: sorgu vektörü süzgeçten geçen her parçayla karşılaştırılır. Yaklaşık 60 parçalık
/// derlemde bu birkaç milisaniyedir ve sonuç kesindir; yaklaşık en yakın komşu indeksi (DiskANN,
/// <c>VECTOR_SEARCH</c>) ancak yüz binlerce satırda anlam kazanır ve isabetten bir miktar ödün verir.
/// </remarks>
internal sealed partial class SqlPolicySearch(
    TripWiseDbContext db,
    IEmbeddingGenerator<string, Embedding<float>> embedder,
    IOptions<KnowledgeOptions> options,
    ILogger<SqlPolicySearch> logger) : IPolicySearch
{
    // Firma süzgeci: firma verildiyse o firmanın belgeleri + platform belgeleri (CompanyId boş).
    // "tripwise" verilirse hiçbir firma slug'ı eşleşmez, yalnızca platform belgeleri kalır.
    // Tüm değerler parametredir; metin birleştirme yoktur (SQL enjeksiyonu mümkün değil).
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

        // Yalnızca vektör aramasında veritabanı tam topK satır döner. Hibritte sözcük puanı bellekte hesaplandığı
        // için süzgeçten geçen tüm parçalar çekilir (derlem küçük; büyüseydi bu adım tam metin indeksine taşınırdı).
        var take = settings.HybridSearch ? int.MaxValue : topK;

        var rows = await db.Database
            .SqlQueryRaw<ChunkRow>(
                SearchSql,
                new SqlParameter("@take", SqlDbType.Int) { Value = take },
                new SqlParameter("@query", new SqlVector<float>(vector)),
                new SqlParameter("@company", SqlDbType.NVarChar, 100) { Value = (object?)company ?? DBNull.Value })
            .ToListAsync(cancellationToken);

        // Satırlar uzaklığa göre sıralı geldiği için ilk satır en benzer parçadır.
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

    /// <summary>Vektör sıralaması ile BM25 sözcük sıralamasını RRF kullanarak birleştirir.</summary>
    internal static List<PolicyChunkHit> FuseWithLexical(string question, List<ChunkRow> rowsByDistance, KnowledgeOptions settings, int topK)
    {
        var vectorRanking = Enumerable.Range(0, Math.Min(settings.CandidateCount, rowsByDistance.Count)).ToList();

        // Sözcük puanında belge ve bölüm başlığı da sayılır: firma adı çoğu zaman yalnızca başlıkta geçer.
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

    /// <summary>Ham SQL sonucunun satırı; özellik adları sorgudaki sütun adlarıyla eşleşir.</summary>
    internal sealed record ChunkRow(
        string Content,
        string? Section,
        string SourcePath,
        string Title,
        string? Category,
        string? CompanySlug,
        double Distance);
}
