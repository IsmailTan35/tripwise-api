using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TripWise.Domain.Trips;
using TripWise.Infrastructure.Identity;

namespace TripWise.Infrastructure.Persistence.Configurations;

internal sealed class TripSeatConfiguration : IEntityTypeConfiguration<TripSeat>
{
    public void Configure(EntityTypeBuilder<TripSeat> builder)
    {
        // rowversion: SQL Server her UPDATE'te bu sütunu kendisi değiştirir. EF, güncellerken
        // "WHERE Id = @id AND RowVersion = @okunanDeger" koşulunu ekler; satır arada değiştiyse 0 satır etkilenir
        // ve DbUpdateConcurrencyException fırlar.
        builder.Property(s => s.RowVersion).IsRowVersion();

        // Bir koltuk bir seferde yalnızca bir kez bulunur.
        builder.HasIndex(s => new { s.TripId, s.SeatId }).IsUnique();
        // Boş koltuk sayımı, koltuk listesi ve doluluk raporu bu indeksi tabloya dönmeden kullanır (covering).
        builder.HasIndex(s => new { s.TripId, s.Status })
            .IncludeProperties(s => new { s.SeatId, s.HeldUntil, s.Price });

        // Süresi dolan tutmaları bulan iş için: yalnızca Held satırlarını içeren küçük (filtreli) indeks.
        builder.HasIndex(s => s.HeldUntil).HasFilter("[Status] = N'Held'");

        builder.HasOne(s => s.Seat)
            .WithMany()
            .HasForeignKey(s => s.SeatId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(s => s.HeldByUserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
