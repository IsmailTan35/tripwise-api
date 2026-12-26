using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TripWise.Domain.Reservations;
using TripWise.Infrastructure.Identity;

namespace TripWise.Infrastructure.Persistence.Configurations;

internal sealed class ReservationConfiguration : IEntityTypeConfiguration<Reservation>
{
    public void Configure(EntityTypeBuilder<Reservation> builder)
    {
        builder.Property(r => r.Pnr).HasMaxLength(10);
        builder.Property(r => r.Currency).HasMaxLength(3).IsFixedLength();
        builder.Property(r => r.ContactEmail).HasMaxLength(256);
        builder.Property(r => r.ContactPhone).HasMaxLength(30);
        builder.Property(r => r.CancellationReason).HasMaxLength(500);
        builder.Property(r => r.RowVersion).IsRowVersion();

        builder.HasIndex(r => r.Pnr).IsUnique();
        builder.HasIndex(r => new { r.UserId, r.CreatedAt });

        // The job that scans for expired reservations uses this index.
        builder.HasIndex(r => new { r.Status, r.ExpiresAt });

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(r => r.UserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(r => r.Trip)
            .WithMany()
            .HasForeignKey(r => r.TripId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasMany(r => r.Items)
            .WithOne()
            .HasForeignKey(i => i.ReservationId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
