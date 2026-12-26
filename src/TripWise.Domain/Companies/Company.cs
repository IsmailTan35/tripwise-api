using TripWise.Domain.Common;

namespace TripWise.Domain.Companies;

/// <summary>Bus company.</summary>
public sealed class Company : Entity
{
    private readonly List<Bus> _buses = [];

    // EF Core uses this parameterless constructor when materializing a row into an object.
    // "null!" is the way to tell the compiler "this field will be filled by EF" (like "!" in TypeScript).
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

    /// <summary>Short name used in URLs and tool parameters (e.g. "poyraz").</summary>
    public string Slug { get; private set; } = null!;

    public string? SupportEmail { get; private set; }

    public string? SupportPhone { get; private set; }

    public bool IsActive { get; private set; } = true;

    public DateTime CreatedAt { get; private set; } = DateTime.UtcNow;

    /// <summary>
    /// Optimistic concurrency stamp: SQL Server increments it itself every time the row changes. The admin screen sends
    /// the value it read back with the update; if someone else changed the row in between, the update is rejected with 409.
    /// </summary>
    public byte[] RowVersion { get; private set; } = [];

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
