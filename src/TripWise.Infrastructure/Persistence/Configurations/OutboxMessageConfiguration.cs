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

        // W3C traceparent 55 karakterdir: "00-<32 hex>-<16 hex>-<2 hex>".
        builder.Property(m => m.TraceParent).HasMaxLength(55).IsUnicode(false);

        // Bekleyen mesajları sırayla çeken iş için filtreli indeks; gönderilen ve kalıcı olarak başarısız olan
        // satırlar indekste yer tutmaz, kuyruk ne kadar eski olursa olsun indeks küçük kalır.
        builder.HasIndex(m => m.OccurredAt).HasFilter("[ProcessedAt] IS NULL AND [FailedAt] IS NULL");
    }
}
