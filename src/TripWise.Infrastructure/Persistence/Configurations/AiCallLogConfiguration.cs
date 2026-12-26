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

        // Çağrı başına maliyet çok küçük olabilir; para sütunlarının genel (10,2) hassasiyeti burada yetmez.
        builder.Property(l => l.EstimatedCost).HasPrecision(12, 6);

        builder.HasIndex(l => l.CreatedAt);

        // Sohbet silinse de çağrı kaydı kalır; yalnızca bağlantısı boşaltılır.
        builder.HasOne<AssistantConversation>()
            .WithMany()
            .HasForeignKey(l => l.ConversationId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
