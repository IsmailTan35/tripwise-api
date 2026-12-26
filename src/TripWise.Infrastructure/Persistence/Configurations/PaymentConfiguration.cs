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

        // The same provider transaction id cannot be written to two payment rows.
        builder.HasIndex(p => new { p.Provider, p.ProviderReference })
            .IsUnique()
            .HasFilter("[ProviderReference] IS NOT NULL");

        // A reservation can have at most ONE pending (Pending) payment at a time. This row is written before going
        // to the provider; a concurrent second request with a different Idempotency-Key gets a uniqueness violation
        // and never reaches the provider (a double click does not cause a double charge).
        // Named index: it does not replace the foreign key's regular (non-unique) IX_Payments_ReservationId index,
        // it is created in addition to it. The regular index is also declared explicitly so it is not dropped by convention.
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
