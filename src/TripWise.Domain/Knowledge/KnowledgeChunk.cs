using TripWise.Domain.Common;

namespace TripWise.Domain.Knowledge;

/// <summary>Belgenin gömülmüş (embedding) bir parçası.</summary>
public sealed class KnowledgeChunk : Entity
{
    /// <summary>bge-m3 modelinin vektör boyutu; SQL Server sütunu vector(1024) olarak tanımlıdır.</summary>
    public const int EmbeddingDimensions = 1024;

    public Guid DocumentId { get; set; }

    public KnowledgeDocument? Document { get; set; }

    /// <summary>Parçanın belgedeki sırası (0'dan başlar).</summary>
    public required int Ordinal { get; set; }

    /// <summary>Parçanın ait olduğu başlık yolu (ör. "İade koşulları > Sefer öncesi"); kaynak gösterirken kullanılır.</summary>
    public string? Section { get; set; }

    public required string Content { get; set; }

    public int TokenCount { get; set; }

    /// <summary>
    /// Gömme vektörü. Alan katmanı SQL Server türlerini bilmez; <c>ReadOnlyMemory&lt;float&gt;</c> ile
    /// <c>vector(1024)</c> arasındaki dönüşümü Infrastructure'daki EF yapılandırması yapar.
    /// </summary>
    public required ReadOnlyMemory<float> Embedding { get; set; }

    public required string EmbeddingModel { get; set; }
}
