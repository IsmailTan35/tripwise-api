using TripWise.Domain.Common;

namespace TripWise.Domain.Reservations;

/// <summary>The passenger named on the ticket. May differ from the account owner (e.g. a family member).</summary>
public sealed class Passenger : Entity
{
    private Passenger()
    {
    }

    public Passenger(Guid? userId, string firstName, string lastName, Gender gender, string? identityNumber = null, DateOnly? birthDate = null)
    {
        UserId = userId;
        FirstName = Guard.NotBlank(firstName, nameof(firstName));
        LastName = Guard.NotBlank(lastName, nameof(lastName));
        Gender = gender;
        IdentityNumber = identityNumber;
        BirthDate = birthDate;
    }

    /// <summary>The account that created the passenger record; may be empty for the guest flow.</summary>
    public Guid? UserId { get; private set; }

    public string FirstName { get; private set; } = null!;

    public string LastName { get; private set; } = null!;

    public Gender Gender { get; private set; }

    /// <summary>Turkish national ID or passport number (optional).</summary>
    public string? IdentityNumber { get; private set; }

    public DateOnly? BirthDate { get; private set; }

    public DateTime CreatedAt { get; private set; } = DateTime.UtcNow;

    public string FullName => $"{FirstName} {LastName}";
}
