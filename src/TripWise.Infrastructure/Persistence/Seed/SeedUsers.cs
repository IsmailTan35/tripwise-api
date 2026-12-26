namespace TripWise.Infrastructure.Persistence.Seed;

/// <summary>E-mails of the development users. Passwords come from <see cref="SeedOptions"/>.</summary>
public static class SeedUsers
{
    public const string AdminEmail = "admin@tripwise.local";

    /// <summary>The company admin of Poyraz Turizm.</summary>
    public const string CompanyAdminEmail = "poyraz.admin@tripwise.local";

    public const string CompanyAdminCompanySlug = "poyraz";

    public const string PassengerEmail = "yolcu@tripwise.local";
}
