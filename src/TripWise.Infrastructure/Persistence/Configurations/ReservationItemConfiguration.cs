using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TripWise.Domain.Reservations;

namespace TripWise.Infrastructure.Persistence.Configurations;

internal sealed class ReservationItemConfiguration : IEntityTypeConfiguration<ReservationItem>
{
    public void Configure(EntityTypeBuilder<ReservationItem> builder)
    {
        builder.Property(i => i.TicketNumber).HasMaxLength(30);

        builder.HasIndex(i => new { i.ReservationId, i.TripSeatId }).IsUnique();

        // Bilet numarası onaydan önce boştur; benzersizlik yalnızca dolu değerler için geçerlidir.
        builder.HasIndex(i => i.TicketNumber).IsUnique().HasFilter("[TicketNumber] IS NOT NULL");

        builder.HasOne(i => i.TripSeat)
            .WithMany()
            .HasForeignKey(i => i.TripSeatId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(i => i.Passenger)
            .WithMany()
            .HasForeignKey(i => i.PassengerId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
