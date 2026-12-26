using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TripWise.Domain.Trips;

namespace TripWise.Infrastructure.Persistence.Configurations;

internal sealed class TripConfiguration : IEntityTypeConfiguration<Trip>
{
    public void Configure(EntityTypeBuilder<Trip> builder)
    {
        // Sefer araması güzergâh + kalkış zamanı ile yapılır; firma ekranları firma + kalkış zamanı ile.
        // INCLUDE sütunları indeksin yaprak sayfalarına eklenir: arama, sefer satırı için tabloya (clustered index)
        // geri dönmeden (key lookup) tüm sütunlarını indeksten okur. Bkz. docs/interview/03-ef-core-sorgu-performansi.md.
        builder.HasIndex(t => new { t.RouteId, t.DepartureAt })
            .IncludeProperties(t => new { t.Status, t.BasePrice, t.BusId, t.CompanyId, t.ArrivalAt });
        builder.HasIndex(t => new { t.CompanyId, t.DepartureAt });
        builder.HasIndex(t => t.DepartureAt);

        // rowversion: yönetim güncellemelerinde "kayıp güncelleme"yi (lost update) engeller; bkz. TripSeatConfiguration.
        builder.Property(t => t.RowVersion).IsRowVersion();

        // Aynı otobüs aynı anda iki sefere çıkamaz.
        builder.HasIndex(t => new { t.BusId, t.DepartureAt }).IsUnique();

        builder.HasOne(t => t.Company)
            .WithMany()
            .HasForeignKey(t => t.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(t => t.Route)
            .WithMany()
            .HasForeignKey(t => t.RouteId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(t => t.Bus)
            .WithMany()
            .HasForeignKey(t => t.BusId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasMany(t => t.Seats)
            .WithOne()
            .HasForeignKey(s => s.TripId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
