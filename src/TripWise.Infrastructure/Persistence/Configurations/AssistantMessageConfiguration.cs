using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TripWise.Domain.Assistant;

namespace TripWise.Infrastructure.Persistence.Configurations;

internal sealed class AssistantMessageConfiguration : IEntityTypeConfiguration<AssistantMessage>
{
    public void Configure(EntityTypeBuilder<AssistantMessage> builder)
    {
        builder.Property(m => m.ToolName).HasMaxLength(100);
        builder.Property(m => m.ToolCallId).HasMaxLength(100);

        builder.HasIndex(m => new { m.ConversationId, m.Sequence }).IsUnique();
    }
}
