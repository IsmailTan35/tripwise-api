using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TripWise.Domain.Trips;

namespace TripWise.Infrastructure.Persistence.Configurations;

internal sealed class TripConfiguration : IEntityTypeConfiguration<Trip>
{
    public void Configure(EntityTypeBuilder<Trip> builder)
    {
        // Trip search is done by route + departure time; company screens by company + departure time.
        // INCLUDE columns are added to the index's leaf pages: the search reads all of a trip row's columns from the index
        // without going back to the table (clustered index) via a key lookup. See docs/interview/03-ef-core-sorgu-performansi.md.
        builder.HasIndex(t => new { t.RouteId, t.DepartureAt })
            .IncludeProperties(t => new { t.Status, t.BasePrice, t.BusId, t.CompanyId, t.ArrivalAt });
        builder.HasIndex(t => new { t.CompanyId, t.DepartureAt });
        builder.HasIndex(t => t.DepartureAt);

        // rowversion: prevents lost updates in admin updates; see TripSeatConfiguration.
        builder.Property(t => t.RowVersion).IsRowVersion();

        // The same bus cannot run two trips at the same time.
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
