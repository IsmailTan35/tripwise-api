using TripWise.Domain.Common;

namespace TripWise.Domain.Knowledge;

/// <summary>A source document in the RAG corpus (a Markdown file under docs/policies).</summary>
public sealed class KnowledgeDocument : Entity
{
    private readonly List<KnowledgeChunk> _chunks = [];

    public required string Title { get; set; }

    /// <summary>The document's path in the corpus (e.g. "poyraz-iade-iptal.md"); unique.</summary>
    public required string SourcePath { get; set; }

    /// <summary>The company the document belongs to, if any; empty for a general document.</summary>
    public Guid? CompanyId { get; set; }

    /// <summary>Document type (e.g. "iade", "bagaj", "sss").</summary>
    public string? Category { get; set; }

    /// <summary>SHA-256 hash of the content; an unchanged document is not re-embedded.</summary>
    public required string ContentHash { get; set; }

    public DateTime IngestedAt { get; set; } = DateTime.UtcNow;

    public IReadOnlyCollection<KnowledgeChunk> Chunks => _chunks;

    public void AddChunk(KnowledgeChunk chunk)
    {
        ArgumentNullException.ThrowIfNull(chunk);
        _chunks.Add(chunk);
    }

    public void ClearChunks() => _chunks.Clear();
}
