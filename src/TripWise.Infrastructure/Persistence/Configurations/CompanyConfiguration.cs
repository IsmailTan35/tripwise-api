using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TripWise.Domain.Companies;

namespace TripWise.Infrastructure.Persistence.Configurations;

internal sealed class CompanyConfiguration : IEntityTypeConfiguration<Company>
{
    public void Configure(EntityTypeBuilder<Company> builder)
    {
        builder.Property(c => c.Name).HasMaxLength(100);
        builder.Property(c => c.Slug).HasMaxLength(50);
        builder.Property(c => c.SupportEmail).HasMaxLength(256);
        builder.Property(c => c.SupportPhone).HasMaxLength(30);

        builder.HasIndex(c => c.Slug).IsUnique();

        // rowversion: prevents lost updates in admin updates; see TripSeatConfiguration.
        builder.Property(c => c.RowVersion).IsRowVersion();

        // Deleting a company does not automatically delete its buses (Restrict): prevents accidental bulk deletion.
        builder.HasMany(c => c.Buses)
            .WithOne()
            .HasForeignKey(b => b.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
