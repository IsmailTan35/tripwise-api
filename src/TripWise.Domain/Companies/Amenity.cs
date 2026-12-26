using TripWise.Domain.Common;

namespace TripWise.Domain.Companies;

/// <summary>Bus amenity (Wi-Fi, USB, snacks...). Has a many-to-many relationship with buses.</summary>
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
