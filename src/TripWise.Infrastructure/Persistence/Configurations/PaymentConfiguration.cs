using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TripWise.Domain.Payments;
using TripWise.Domain.Reservations;

namespace TripWise.Infrastructure.Persistence.Configurations;

internal sealed class PaymentConfiguration : IEntityTypeConfiguration<Payment>
{
    public void Configure(EntityTypeBuilder<Payment> builder)
    {
        builder.Property(p => p.Currency).HasMaxLength(3).IsFixedLength();
        builder.Property(p => p.Provider).HasMaxLength(50);
        builder.Property(p => p.ProviderReference).HasMaxLength(100);
        builder.Property(p => p.FailureReason).HasMaxLength(500);

        // Sağlayıcının aynı işlem kimliği iki ödeme satırına yazılamaz.
        builder.HasIndex(p => new { p.Provider, p.ProviderReference })
            .IsUnique()
            .HasFilter("[ProviderReference] IS NOT NULL");

        // Bir rezervasyonun aynı anda en çok BİR bekleyen (Pending) ödemesi olabilir. Tahsilata gitmeden önce
        // bu satır yazılır; farklı Idempotency-Key ile gelen eşzamanlı ikinci istek benzersizlik ihlali alır ve
        // sağlayıcıya hiç gitmez (çift tıklamada çift tahsilat olmaz).
        // Adlı indeks: yabancı anahtarın olağan (benzersiz olmayan) IX_Payments_ReservationId indeksinin yerine
        // geçmez, ona ek olarak oluşur. Olağan indeks de açıkça yazılır ki kural gereği düşürülmesin.
        builder.HasIndex(p => p.ReservationId);
        builder.HasIndex(p => p.ReservationId, "IX_Payments_ReservationId_Pending")
            .IsUnique()
            .HasFilter("[Status] = N'Pending'");

        builder.HasOne<Reservation>()
            .WithMany()
            .HasForeignKey(p => p.ReservationId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
