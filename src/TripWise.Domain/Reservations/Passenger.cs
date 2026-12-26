using TripWise.Domain.Common;

namespace TripWise.Domain.Reservations;

/// <summary>Bilette adı geçen yolcu. Hesap sahibinden farklı olabilir (ör. aile üyesi).</summary>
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

    /// <summary>Yolcu kaydını oluşturan hesap; misafir akışı için boş olabilir.</summary>
    public Guid? UserId { get; private set; }

    public string FirstName { get; private set; } = null!;

    public string LastName { get; private set; } = null!;

    public Gender Gender { get; private set; }

    /// <summary>T.C. kimlik ya da pasaport numarası (isteğe bağlı).</summary>
    public string? IdentityNumber { get; private set; }

    public DateOnly? BirthDate { get; private set; }

    public DateTime CreatedAt { get; private set; } = DateTime.UtcNow;

    public string FullName => $"{FirstName} {LastName}";
}
