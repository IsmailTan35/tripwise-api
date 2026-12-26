namespace TripWise.Infrastructure.Persistence.Seed;

/// <summary>
/// The "Seed" section. Passwords are not hard-coded: they come from environment variables (Seed__AdminPassword etc.),
/// and the development values are in <c>.env.example</c>. A user whose password is not provided is not created.
/// </summary>
public sealed class SeedOptions
{
    public const string SectionName = "Seed";

    public bool Enabled { get; set; }

    /// <summary>How many days of trips to generate, starting from today.</summary>
    public int Days { get; set; } = 30;

    public string? AdminPassword { get; set; }

    public string? CompanyAdminPassword { get; set; }

    public string? PassengerPassword { get; set; }
}
