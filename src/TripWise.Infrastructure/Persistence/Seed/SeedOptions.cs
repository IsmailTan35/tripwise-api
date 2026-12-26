namespace TripWise.Infrastructure.Persistence.Seed;

/// <summary>
/// "Seed" bölümü. Parolalar koda gömülmez: ortam değişkenlerinden (Seed__AdminPassword vb.) gelir,
/// geliştirme değerleri <c>.env.example</c> içindedir. Parolası verilmeyen kullanıcı oluşturulmaz.
/// </summary>
public sealed class SeedOptions
{
    public const string SectionName = "Seed";

    public bool Enabled { get; set; }

    /// <summary>Bugünden itibaren kaç günlük sefer üretilecek.</summary>
    public int Days { get; set; } = 30;

    public string? AdminPassword { get; set; }

    public string? CompanyAdminPassword { get; set; }

    public string? PassengerPassword { get; set; }
}
