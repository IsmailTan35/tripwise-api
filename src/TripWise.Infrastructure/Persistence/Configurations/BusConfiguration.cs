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

        // rowversion: yönetim güncellemelerinde "kayıp güncelleme"yi (lost update) engeller; bkz. TripSeatConfiguration.
        builder.Property(b => b.RowVersion).IsRowVersion();

        // Koltuklar otobüsün parçasıdır; otobüs silinince onlar da silinir (Cascade).
        builder.HasMany(b => b.Seats)
            .WithOne()
            .HasForeignKey(s => s.BusId)
            .OnDelete(DeleteBehavior.Cascade);

        // Çoka-çok: ara tablo (BusAmenities) için ayrı bir sınıf yazılmaz; EF iki yabancı anahtarlı tabloyu
        // kendisi yönetir. Amenity tarafında geri gezinme (navigation) yoktur.
        builder.HasMany(b => b.Amenities)
            .WithMany()
            .UsingEntity<Dictionary<string, object>>(
                "BusAmenities",
                right => right.HasOne<Amenity>().WithMany().HasForeignKey("AmenityId").OnDelete(DeleteBehavior.Cascade),
                left => left.HasOne<Bus>().WithMany().HasForeignKey("BusId").OnDelete(DeleteBehavior.Cascade),
                join => join.HasKey("BusId", "AmenityId"));
    }
}
