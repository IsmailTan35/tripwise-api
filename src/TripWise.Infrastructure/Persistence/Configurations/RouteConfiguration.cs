using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TripWise.Domain.Companies;
using TripWise.Domain.Routes;

namespace TripWise.Infrastructure.Persistence.Configurations;

internal sealed class RouteConfiguration : IEntityTypeConfiguration<Route>
{
    public void Configure(EntityTypeBuilder<Route> builder)
    {
        builder.Property(r => r.Code).HasMaxLength(50);
        builder.Property(r => r.Name).HasMaxLength(200);

        builder.HasIndex(r => new { r.CompanyId, r.Code }).IsUnique();
        builder.HasIndex(r => new { r.OriginStationId, r.DestinationStationId });

        // rowversion: yönetim güncellemelerinde "kayıp güncelleme"yi (lost update) engeller; bkz. TripSeatConfiguration.
        builder.Property(r => r.RowVersion).IsRowVersion();

        builder.HasOne<Company>()
            .WithMany()
            .HasForeignKey(r => r.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(r => r.OriginStation)
            .WithMany()
            .HasForeignKey(r => r.OriginStationId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(r => r.DestinationStation)
            .WithMany()
            .HasForeignKey(r => r.DestinationStationId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasMany(r => r.Stops)
            .WithOne()
            .HasForeignKey(s => s.RouteId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
