namespace TripWise.Infrastructure.Persistence.Seed;

/// <summary>Geliştirme kullanıcılarının e-postaları. Parolalar <see cref="SeedOptions"/> üzerinden gelir.</summary>
public static class SeedUsers
{
    public const string AdminEmail = "admin@tripwise.local";

    /// <summary>Poyraz Turizm'in firma yöneticisi.</summary>
    public const string CompanyAdminEmail = "poyraz.admin@tripwise.local";

    public const string CompanyAdminCompanySlug = "poyraz";

    public const string PassengerEmail = "yolcu@tripwise.local";
}
