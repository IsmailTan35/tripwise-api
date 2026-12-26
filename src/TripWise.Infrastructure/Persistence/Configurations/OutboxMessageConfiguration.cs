using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TripWise.Domain.Messaging;

namespace TripWise.Infrastructure.Persistence.Configurations;

internal sealed class OutboxMessageConfiguration : IEntityTypeConfiguration<OutboxMessage>
{
    public void Configure(EntityTypeBuilder<OutboxMessage> builder)
    {
        builder.Property(m => m.Type).HasMaxLength(200);
        builder.Property(m => m.LastError).HasMaxLength(2000);

        // A W3C traceparent is 55 characters: "00-<32 hex>-<16 hex>-<2 hex>".
        builder.Property(m => m.TraceParent).HasMaxLength(55).IsUnicode(false);

        // Filtered index for the job that pulls pending messages in order; sent and permanently failed rows
        // take no space in the index, so it stays small no matter how old the queue gets.
        builder.HasIndex(m => m.OccurredAt).HasFilter("[ProcessedAt] IS NULL AND [FailedAt] IS NULL");
    }
}
