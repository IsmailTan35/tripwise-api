using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TripWise.Domain.Companies;

namespace TripWise.Infrastructure.Persistence.Configurations;

internal sealed class BusConfiguration : IEntityTypeConfiguration<Bus>
{
    public void Configure(EntityTypeBuilder<Bus> builder)
    {
        builder.Property(b => b.PlateNumber).HasMaxLength(20);
        builder.Property(b => b.Model).HasMaxLength(100);

        builder.HasIndex(b => b.PlateNumber).IsUnique();

        // rowversion: prevents lost updates in admin updates; see TripSeatConfiguration.
        builder.Property(b => b.RowVersion).IsRowVersion();

        // Seats are part of the bus; when the bus is deleted they are deleted too (Cascade).
        builder.HasMany(b => b.Seats)
            .WithOne()
            .HasForeignKey(s => s.BusId)
            .OnDelete(DeleteBehavior.Cascade);

        // Many-to-many: no separate class is written for the join table (BusAmenities); EF manages the table with
        // the two foreign keys itself. There is no back navigation on the Amenity side.
        builder.HasMany(b => b.Amenities)
            .WithMany()
            .UsingEntity<Dictionary<string, object>>(
                "BusAmenities",
                right => right.HasOne<Amenity>().WithMany().HasForeignKey("AmenityId").OnDelete(DeleteBehavior.Cascade),
                left => left.HasOne<Bus>().WithMany().HasForeignKey("BusId").OnDelete(DeleteBehavior.Cascade),
                join => join.HasKey("BusId", "AmenityId"));
    }
}
