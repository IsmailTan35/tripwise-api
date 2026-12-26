using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TripWise.Domain.Trips;
using TripWise.Infrastructure.Identity;

namespace TripWise.Infrastructure.Persistence.Configurations;

internal sealed class TripSeatConfiguration : IEntityTypeConfiguration<TripSeat>
{
    public void Configure(EntityTypeBuilder<TripSeat> builder)
    {
        // rowversion: SQL Server changes this column itself on every UPDATE. When updating, EF adds the condition
        // "WHERE Id = @id AND RowVersion = @valueRead"; if the row changed in the meantime, 0 rows are affected
        // and DbUpdateConcurrencyException is thrown.
        builder.Property(s => s.RowVersion).IsRowVersion();

        // A seat appears only once in a trip.
        builder.HasIndex(s => new { s.TripId, s.SeatId }).IsUnique();
        // The free seat count, the seat list and the occupancy report use this index without going back to the table (covering).
        builder.HasIndex(s => new { s.TripId, s.Status })
            .IncludeProperties(s => new { s.SeatId, s.HeldUntil, s.Price });

        // For the job that finds expired holds: a small (filtered) index containing only Held rows.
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
