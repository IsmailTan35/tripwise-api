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
/// İçe aktarma hattı: dosyayı oku → ön bilgiyi ve bölümleri ayrıştır → bölüm içinde parçala → göm → yaz.
/// İdempotenttir: belge başına bir içerik özeti saklanır; özet aynıysa belgeye hiç dokunulmaz (gömme çağrısı da yok).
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
            // O ana kadar yazılan belgeler yerinde kalır; sonraki çalıştırma kaldığı yerden devam eder.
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

        // Klasör yoksa ya da boşsa hata dönülür; "hiç dosya yok" durumunu "bütün belgeler kaldırıldı" diye
        // yorumlayıp derlemi silmek, yanlış bir yol ayarının bedelini çok ağır yapardı.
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

            // Gömme çağrısı transaction dışında yapılır: model yavaşsa veritabanı kilidi açık beklemez.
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

                // Belge ve parçaları tek SaveChanges içinde, yani tek transaction'da yazılır.
                await db.SaveChangesAsync(cancellationToken);
                outcomes.Add(new IngestedDocument(fileName, IngestionStatus.Added, chunks.Count));
            }
            else
            {
                // Eski parçaların silinmesi ve yenilerinin yazılması tek transaction'dadır:
                // arama hiçbir an belgenin yarım hâlini görmez.
                await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

                // ExecuteDeleteAsync: satırları belleğe yüklemeden tek DELETE çalıştırır.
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

        // Klasörde artık olmayan belgeler silinir; parçaları yabancı anahtardaki ON DELETE CASCADE ile gider.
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

    /// <summary>Bölümleri parçalara çevirir. Parça hiçbir zaman bölüm sınırını aşmaz: her bölüm ayrı bölünür.</summary>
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
    /// Özet yalnızca dosya içeriğini değil, vektörü etkileyen ayarları da kapsar: parça boyutu ya da gömme modeli
    /// değişirse içerik aynı kalsa bile belge yeniden işlenir (eski ayarla üretilmiş vektörler derlemde kalmaz).
    /// </summary>
    internal static string ComputeHash(string text, KnowledgeOptions settings, string modelId)
    {
        var signature = string.Create(
            CultureInfo.InvariantCulture,
            $"v1|{modelId}|{settings.ChunkSize}|{settings.ChunkOverlap}|{settings.EmbedHeadings}\n");

        var bytes = Encoding.UTF8.GetBytes(signature + PolicyDocumentParser.NormalizeNewLines(text));
        return Convert.ToHexStringLower(SHA256.HashData(bytes));
    }

    /// <summary>Kaba tahmin (Türkçe metinde belirteç başına yaklaşık 3 karakter); yalnızca bilgi amaçlı saklanır.</summary>
    private static int EstimateTokens(string content) => Math.Max(1, content.Length / 3);

    [LoggerMessage(Level = LogLevel.Information, Message = "Politika belgeleri içe aktarıldı: {Added} eklendi, {Updated} güncellendi, {Unchanged} değişmedi, {Removed} silindi, {Failed} hatalı; {Chunks} parça gömüldü ({DurationMs} ms).")]
    private static partial void LogIngested(ILogger logger, int added, int updated, int unchanged, int removed, int failed, int chunks, long durationMs);

    [LoggerMessage(Level = LogLevel.Warning, Message = "İçe aktarma yarıda kaldı: gömme modeline ulaşılamadı.")]
    private static partial void LogAiUnavailable(ILogger logger, Exception exception);

    internal sealed record ChunkDraft(string Section, string Content, string EmbeddingText);
}
