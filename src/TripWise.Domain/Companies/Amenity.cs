using TripWise.Domain.Common;

namespace TripWise.Domain.Companies;

/// <summary>Otobüs olanağı (Wi-Fi, USB, ikram...). Otobüslerle çoka-çok ilişkilidir.</summary>
public sealed class Amenity : Entity
{
    private Amenity()
    {
    }

    public Amenity(string code, string name)
    {
        Code = Guard.NotBlank(code, nameof(code)).ToLowerInvariant();
        Name = Guard.NotBlank(name, nameof(name));
    }

    public string Code { get; private set; } = null!;

    public string Name { get; private set; } = null!;
}
