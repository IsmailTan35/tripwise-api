using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TripWise.Application.Common.Ai;
using TripWise.Application.Common.Persistence;
using TripWise.Application.Common.Results;
using TripWise.Application.Features.Knowledge;
using TripWise.Domain.Knowledge;

namespace TripWise.Infrastructure.Knowledge;

/// <summary>
/// Ingestion pipeline: read the file → parse the front matter and sections → chunk within a section → embed → write.
/// Idempotent: a content hash is stored per document; if the hash is unchanged the document is not touched at all (no embedding call either).
/// </summary>
internal sealed partial class PolicyIngestionService(
    IApplicationDbContext db,
    IEmbeddingGenerator<string, Embedding<float>> embedder,
    PolicyFileLocator locator,
    IngestionLock ingestionLock,
    IOptions<KnowledgeOptions> options,
    TimeProvider clock,
    ILogger<PolicyIngestionService> logger) : IKnowledgeIngestionService
{
    public async Task<Result<IngestionReport>> IngestAsync(CancellationToken cancellationToken)
    {
        if (!ingestionLock.TryEnter())
        {
            return KnowledgeErrors.IngestionInProgress();
        }

        try
        {
            return await IngestCoreAsync(cancellationToken);
        }
        catch (AiUnavailableException exception)
        {
            // Documents written up to that point stay in place; the next run continues where it left off.
            LogAiUnavailable(logger, exception);
            return KnowledgeErrors.AiUnavailable();
        }
        finally
        {
            ingestionLock.Exit();
        }
    }

    private async Task<Result<IngestionReport>> IngestCoreAsync(CancellationToken cancellationToken)
    {
        var started = Stopwatch.GetTimestamp();
        var directory = locator.FindDirectory();
        var files = directory is null ? [] : PolicyFileLocator.ListDocuments(directory);

        // An error is returned if the folder is missing or empty; interpreting "no files at all" as "all documents
        // were removed" and deleting the corpus would make a wrong path setting far too costly.
        if (files.Count == 0)
        {
            return KnowledgeErrors.PoliciesNotFound(locator.ConfiguredPath);
        }

        var settings = options.Value;
        var modelId = embedder.GetService<EmbeddingGeneratorMetadata>()?.DefaultModelId ?? "unknown";
        var companyIds = await db.Companies.AsNoTracking().ToDictionaryAsync(c => c.Slug, c => c.Id, StringComparer.Ordinal, cancellationToken);
        var existing = await db.KnowledgeDocuments.ToDictionaryAsync(d => d.SourcePath, StringComparer.Ordinal, cancellationToken);

        var outcomes = new List<IngestedDocument>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var embeddedChunks = 0;
        long embeddingTicks = 0;

        foreach (var file in files)
        {
            var fileName = Path.GetFileName(file);
            seen.Add(fileName);

            var text = await File.ReadAllTextAsync(file, Encoding.UTF8, cancellationToken);
            var parsed = PolicyDocumentParser.Parse(fileName, text);

            if (parsed.IsFailure)
            {
                outcomes.Add(new IngestedDocument(fileName, IngestionStatus.Failed, 0, parsed.Error.Message));
                continue;
            }

            var document = parsed.Value;
            Guid? companyId = null;

            if (document.Company != PolicyDocumentParser.PlatformCompany)
            {
                if (!companyIds.TryGetValue(document.Company, out var id))
                {
                    outcomes.Add(new IngestedDocument(fileName, IngestionStatus.Failed, 0, $"Bilinmeyen firma: {document.Company}"));
                    continue;
                }

                companyId = id;
            }

            var hash = ComputeHash(text, settings, modelId);
            existing.TryGetValue(fileName, out var stored);

            if (stored is not null && stored.ContentHash == hash)
            {
                outcomes.Add(new IngestedDocument(fileName, IngestionStatus.Unchanged, 0));
                continue;
            }

            var pieces = BuildChunks(document, settings);

            // The embedding call is made outside the transaction: if the model is slow, no database lock is held open meanwhile.
            var embedStarted = Stopwatch.GetTimestamp();
            var embeddings = await embedder.GenerateAsync(pieces.Select(p => p.EmbeddingText), cancellationToken: cancellationToken);
            embeddingTicks += Stopwatch.GetTimestamp() - embedStarted;

            if (embeddings.Any(e => e.Vector.Length != KnowledgeChunk.EmbeddingDimensions))
            {
                outcomes.Add(new IngestedDocument(
                    fileName,
                    IngestionStatus.Failed,
                    0,
                    $"Gömme modeli {embeddings[0].Vector.Length} boyutlu vektör üretti; sütun {KnowledgeChunk.EmbeddingDimensions} boyut bekliyor."));
                continue;
            }

            var chunks = pieces
                .Select((piece, index) => new KnowledgeChunk
                {
                    Ordinal = index,
                    Section = piece.Section,
                    Content = piece.Content,
                    TokenCount = EstimateTokens(piece.Content),
                    Embedding = embeddings[index].Vector,
                    EmbeddingModel = modelId,
                })
                .ToList();

            if (stored is null)
            {
                var added = new KnowledgeDocument
                {
                    Title = document.Title,
                    SourcePath = fileName,
                    CompanyId = companyId,
                    Category = document.Category,
                    ContentHash = hash,
                    IngestedAt = clock.GetUtcNow().UtcDateTime,
                };

                chunks.ForEach(added.AddChunk);
                db.KnowledgeDocuments.Add(added);

                // The document and its chunks are written in a single SaveChanges, i.e. in one transaction.
                await db.SaveChangesAsync(cancellationToken);
                outcomes.Add(new IngestedDocument(fileName, IngestionStatus.Added, chunks.Count));
            }
            else
            {
                // Deleting the old chunks and writing the new ones happens in one transaction:
                // search never sees a half-written document.
                await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

                // ExecuteDeleteAsync: runs a single DELETE without loading the rows into memory.
                await db.KnowledgeChunks.Where(c => c.DocumentId == stored.Id).ExecuteDeleteAsync(cancellationToken);

                stored.Title = document.Title;
                stored.CompanyId = companyId;
                stored.Category = document.Category;
                stored.ContentHash = hash;
                stored.IngestedAt = clock.GetUtcNow().UtcDateTime;

                foreach (var chunk in chunks)
                {
                    chunk.DocumentId = stored.Id;
                    db.KnowledgeChunks.Add(chunk);
                }

                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                outcomes.Add(new IngestedDocument(fileName, IngestionStatus.Updated, chunks.Count));
            }

            embeddedChunks += chunks.Count;
        }

        // Documents no longer in the folder are deleted; their chunks go with them via ON DELETE CASCADE on the foreign key.
        foreach (var (path, stale) in existing.Where(pair => !seen.Contains(pair.Key)))
        {
            db.KnowledgeDocuments.Remove(stale);
            outcomes.Add(new IngestedDocument(path, IngestionStatus.Removed, 0));
        }

        await db.SaveChangesAsync(cancellationToken);

        var report = new IngestionReport(
            Added: outcomes.Count(o => o.Status == IngestionStatus.Added),
            Updated: outcomes.Count(o => o.Status == IngestionStatus.Updated),
            Unchanged: outcomes.Count(o => o.Status == IngestionStatus.Unchanged),
            Removed: outcomes.Count(o => o.Status == IngestionStatus.Removed),
            Failed: outcomes.Count(o => o.Status == IngestionStatus.Failed),
            ChunksEmbedded: embeddedChunks,
            EmbeddingMs: (long)Stopwatch.GetElapsedTime(0, embeddingTicks).TotalMilliseconds,
            DurationMs: (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds,
            Documents: outcomes);

        LogIngested(logger, report.Added, report.Updated, report.Unchanged, report.Removed, report.Failed, report.ChunksEmbedded, report.DurationMs);
        return report;
    }

    /// <summary>Turns sections into chunks. A chunk never crosses a section boundary: each section is split separately.</summary>
    internal static List<ChunkDraft> BuildChunks(PolicyDocument document, KnowledgeOptions settings)
    {
        var drafts = new List<ChunkDraft>();

        foreach (var section in document.Sections)
        {
            foreach (var content in MarkdownChunker.Split(section.Content, settings.ChunkSize, settings.ChunkOverlap))
            {
                var embeddingText = settings.EmbedHeadings
                    ? $"{document.Title} - {section.Heading}\n{content}"
                    : content;

                drafts.Add(new ChunkDraft(section.Heading, content, embeddingText));
            }
        }

        return drafts;
    }

    /// <summary>
    /// The hash covers not only the file content but also the settings that affect the vector: if the chunk size or the
    /// embedding model changes, the document is reprocessed even if the content is the same (no vectors produced with the old settings remain in the corpus).
    /// </summary>
    internal static string ComputeHash(string text, KnowledgeOptions settings, string modelId)
    {
        var signature = string.Create(
            CultureInfo.InvariantCulture,
            $"v1|{modelId}|{settings.ChunkSize}|{settings.ChunkOverlap}|{settings.EmbedHeadings}\n");

        var bytes = Encoding.UTF8.GetBytes(signature + PolicyDocumentParser.NormalizeNewLines(text));
        return Convert.ToHexStringLower(SHA256.HashData(bytes));
    }

    /// <summary>Rough estimate (about 3 characters per token in Turkish text); stored for information only.</summary>
    private static int EstimateTokens(string content) => Math.Max(1, content.Length / 3);

    [LoggerMessage(Level = LogLevel.Information, Message = "Politika belgeleri içe aktarıldı: {Added} eklendi, {Updated} güncellendi, {Unchanged} değişmedi, {Removed} silindi, {Failed} hatalı; {Chunks} parça gömüldü ({DurationMs} ms).")]
    private static partial void LogIngested(ILogger logger, int added, int updated, int unchanged, int removed, int failed, int chunks, long durationMs);

    [LoggerMessage(Level = LogLevel.Warning, Message = "İçe aktarma yarıda kaldı: gömme modeline ulaşılamadı.")]
    private static partial void LogAiUnavailable(ILogger logger, Exception exception);

    internal sealed record ChunkDraft(string Section, string Content, string EmbeddingText);
}
