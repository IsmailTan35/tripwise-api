using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace TripWise.Infrastructure.Persistence;

/// <summary>
/// Design-time commands such as <c>dotnet ef migrations add</c> create the DbContext with this factory
/// without running the application. Generating a migration does not connect to the database; the connection
/// string is only needed for <c>database update</c> and is read from an environment variable.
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
