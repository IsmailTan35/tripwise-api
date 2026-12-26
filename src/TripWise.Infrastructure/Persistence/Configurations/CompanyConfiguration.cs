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

        // rowversion: yönetim güncellemelerinde "kayıp güncelleme"yi (lost update) engeller; bkz. TripSeatConfiguration.
        builder.Property(c => c.RowVersion).IsRowVersion();

        // Firma silinince otobüsleri kendiliğinden silinmez (Restrict): yanlışlıkla toplu silmeyi engeller.
        builder.HasMany(c => c.Buses)
            .WithOne()
            .HasForeignKey(b => b.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
