using TripWise.Application.Common.Results;

namespace TripWise.Application.Features.Knowledge;

/// <summary>Reads the policy documents, chunks and embeds them, and writes them to the database. Idempotent.</summary>
public interface IKnowledgeIngestionService
{
    Task<Result<IngestionReport>> IngestAsync(CancellationToken cancellationToken);
}

public enum IngestionStatus
{
    /// <summary>The document was added for the first time.</summary>
    Added = 0,

    /// <summary>The content (or the chunking setting) had changed; the old chunks were deleted and new ones written.</summary>
    Updated = 1,

    /// <summary>The content hash is the same; nothing was re-embedded.</summary>
    Unchanged = 2,

    /// <summary>The file is no longer in the folder; the document and its chunks were deleted.</summary>
    Removed = 3,

    /// <summary>The document could not be processed (malformed front matter, unknown company); its old version, if any, was left in place.</summary>
    Failed = 4,
}

public sealed record IngestedDocument(string FileName, IngestionStatus Status, int Chunks, string? Error = null);

public sealed record IngestionReport(
    int Added,
    int Updated,
    int Unchanged,
    int Removed,
    int Failed,
    int ChunksEmbedded,
    long EmbeddingMs,
    long DurationMs,
    IReadOnlyList<IngestedDocument> Documents);
