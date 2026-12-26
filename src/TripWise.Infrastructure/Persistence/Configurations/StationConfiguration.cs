using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TripWise.Domain.Routes;

namespace TripWise.Infrastructure.Persistence.Configurations;

internal sealed class StationConfiguration : IEntityTypeConfiguration<Station>
{
    public void Configure(EntityTypeBuilder<Station> builder)
    {
        builder.Property(s => s.City).HasMaxLength(100).UseCollation(Collations.CaseAndAccentInsensitive);
        builder.Property(s => s.Name).HasMaxLength(150).UseCollation(Collations.CaseAndAccentInsensitive);

        builder.HasIndex(s => new { s.City, s.Name }).IsUnique();
    }
}
