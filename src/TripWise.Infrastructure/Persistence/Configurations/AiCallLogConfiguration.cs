using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TripWise.Domain.Assistant;

namespace TripWise.Infrastructure.Persistence.Configurations;

internal sealed class AiCallLogConfiguration : IEntityTypeConfiguration<AiCallLog>
{
    public void Configure(EntityTypeBuilder<AiCallLog> builder)
    {
        builder.Property(l => l.Operation).HasMaxLength(50);
        builder.Property(l => l.Model).HasMaxLength(100);
        builder.Property(l => l.Tier).HasMaxLength(20);
        builder.Property(l => l.RoutingReason).HasMaxLength(500);
        builder.Property(l => l.Error).HasMaxLength(2000);

        // The cost per call can be very small; the general (10,2) precision of money columns is not enough here.
        builder.Property(l => l.EstimatedCost).HasPrecision(12, 6);

        builder.HasIndex(l => l.CreatedAt);

        // The call log stays even if the conversation is deleted; only its link is cleared.
        builder.HasOne<AssistantConversation>()
            .WithMany()
            .HasForeignKey(l => l.ConversationId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
