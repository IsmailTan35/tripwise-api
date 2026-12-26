using TripWise.Domain.Common;

namespace TripWise.Domain.Knowledge;

/// <summary>RAG derlemindeki bir kaynak belge (docs/policies altındaki bir Markdown dosyası).</summary>
public sealed class KnowledgeDocument : Entity
{
    private readonly List<KnowledgeChunk> _chunks = [];

    public required string Title { get; set; }

    /// <summary>Belgenin derlemdeki yolu (ör. "poyraz-iade-iptal.md"); benzersizdir.</summary>
    public required string SourcePath { get; set; }

    /// <summary>Belge bir firmaya aitse o firma; genel belge ise boş.</summary>
    public Guid? CompanyId { get; set; }

    /// <summary>Belge türü (ör. "iade", "bagaj", "sss").</summary>
    public string? Category { get; set; }

    /// <summary>İçeriğin SHA-256 özeti; değişmeyen belge yeniden gömülmez.</summary>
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
