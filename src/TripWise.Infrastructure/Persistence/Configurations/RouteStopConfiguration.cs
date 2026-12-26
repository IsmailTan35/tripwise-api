using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TripWise.Domain.Routes;

namespace TripWise.Infrastructure.Persistence.Configurations;

internal sealed class RouteStopConfiguration : IEntityTypeConfiguration<RouteStop>
{
    public void Configure(EntityTypeBuilder<RouteStop> builder)
    {
        builder.HasIndex(s => new { s.RouteId, s.Sequence }).IsUnique();
        builder.HasIndex(s => new { s.RouteId, s.StationId }).IsUnique();

        builder.HasOne(s => s.Station)
            .WithMany()
            .HasForeignKey(s => s.StationId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
