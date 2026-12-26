using TripWise.Domain.Common;

namespace TripWise.Domain.Routes;

/// <summary>Station / bus terminal. A city can have more than one station.</summary>
public sealed class Station : Entity
{
    private Station()
    {
    }

    public Station(string city, string name)
    {
        City = Guard.NotBlank(city, nameof(city));
        Name = Guard.NotBlank(name, nameof(name));
    }

    public string City { get; private set; } = null!;

    public string Name { get; private set; } = null!;

    public bool IsActive { get; private set; } = true;

    public void Rename(string city, string name)
    {
        City = Guard.NotBlank(city, nameof(city));
        Name = Guard.NotBlank(name, nameof(name));
    }

    public void Deactivate() => IsActive = false;

    public void Activate() => IsActive = true;
}
