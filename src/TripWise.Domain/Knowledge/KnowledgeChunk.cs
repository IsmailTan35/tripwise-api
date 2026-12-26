using TripWise.Domain.Common;

namespace TripWise.Domain.Knowledge;

/// <summary>An embedded chunk of a document.</summary>
public sealed class KnowledgeChunk : Entity
{
    /// <summary>Vector dimension of the bge-m3 model; the SQL Server column is defined as vector(1024).</summary>
    public const int EmbeddingDimensions = 1024;

    public Guid DocumentId { get; set; }

    public KnowledgeDocument? Document { get; set; }

    /// <summary>The chunk's position in the document (starts at 0).</summary>
    public required int Ordinal { get; set; }

    /// <summary>The heading path the chunk belongs to (e.g. "İade koşulları > Sefer öncesi"); used when citing sources.</summary>
    public string? Section { get; set; }

    public required string Content { get; set; }

    public int TokenCount { get; set; }

    /// <summary>
    /// Embedding vector. The domain layer does not know SQL Server types; the conversion between
    /// <c>ReadOnlyMemory&lt;float&gt;</c> and <c>vector(1024)</c> is done by the EF configuration in Infrastructure.
    /// </summary>
    public required ReadOnlyMemory<float> Embedding { get; set; }

    public required string EmbeddingModel { get; set; }
}
