using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace TripWise.Infrastructure.Persistence;

/// <summary>
/// <c>dotnet ef migrations add</c> gibi tasarım zamanı komutları, uygulamayı çalıştırmadan DbContext'i bu
/// fabrika ile oluşturur. Migration üretmek veritabanına bağlanmaz; bağlantı dizesi yalnızca
/// <c>database update</c> için gerekir ve ortam değişkeninden okunur.
/// </summary>
internal sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<TripWiseDbContext>
{
    public TripWiseDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__SqlServer")
            ?? "Server=localhost;Database=TripWise_DesignTime;Integrated Security=true;TrustServerCertificate=True";

        var options = new DbContextOptionsBuilder<TripWiseDbContext>()
            .UseSqlServer(connectionString, sql => sql.UseCompatibilityLevel(PersistenceInstaller.SqlServer2025CompatibilityLevel))
            .Options;

        return new TripWiseDbContext(options);
    }
}
