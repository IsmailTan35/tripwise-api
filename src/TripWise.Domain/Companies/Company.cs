using TripWise.Domain.Common;

namespace TripWise.Domain.Companies;

/// <summary>Otobüs firması.</summary>
public sealed class Company : Entity
{
    private readonly List<Bus> _buses = [];

    // EF Core, satırı nesneye çevirirken bu parametresiz kurucuyu kullanır.
    // "null!" derleyiciye "bu alan EF tarafından doldurulacak" demenin yoludur (TypeScript'teki "!" gibi).
    private Company()
    {
    }

    public Company(string name, string slug, string? supportEmail = null, string? supportPhone = null)
    {
        Name = Guard.NotBlank(name, nameof(name));
        Slug = Guard.NotBlank(slug, nameof(slug)).ToLowerInvariant();
        SupportEmail = supportEmail;
        SupportPhone = supportPhone;
    }

    public string Name { get; private set; } = null!;

    /// <summary>URL ve araç parametrelerinde kullanılan kısa ad (ör. "poyraz").</summary>
    public string Slug { get; private set; } = null!;

    public string? SupportEmail { get; private set; }

    public string? SupportPhone { get; private set; }

    public bool IsActive { get; private set; } = true;

    public DateTime CreatedAt { get; private set; } = DateTime.UtcNow;

    public IReadOnlyCollection<Bus> Buses => _buses;

    public void Rename(string name) => Name = Guard.NotBlank(name, nameof(name));

    public void UpdateContact(string? supportEmail, string? supportPhone)
    {
        SupportEmail = supportEmail;
        SupportPhone = supportPhone;
    }

    public void Deactivate() => IsActive = false;

    public void Activate() => IsActive = true;
}
