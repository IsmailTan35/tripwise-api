using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TripWise.Domain.Knowledge;
using TripWise.Infrastructure.Persistence.Converters;

namespace TripWise.Infrastructure.Persistence.Configurations;

internal sealed class KnowledgeChunkConfiguration : IEntityTypeConfiguration<KnowledgeChunk>
{
    public void Configure(EntityTypeBuilder<KnowledgeChunk> builder)
    {
        builder.Property(c => c.Section).HasMaxLength(300);
        builder.Property(c => c.EmbeddingModel).HasMaxLength(100);

        // SQL Server 2025's native vector type. The dimension is part of the column type: a vector of a different dimension cannot be written.
        builder.Property(c => c.Embedding)
            .HasConversion<EmbeddingVectorConverter>()
            .HasColumnType($"vector({KnowledgeChunk.EmbeddingDimensions})");

        builder.HasIndex(c => new { c.DocumentId, c.Ordinal }).IsUnique();
    }
}
