using Microsoft.AspNetCore.Identity;

namespace TripWise.Infrastructure.Identity;

/// <summary>
/// Application user. Derives from ASP.NET Core Identity's user class (e-mail, password hash and lockout
/// counters come from there); the key type is Guid. Because Identity is an infrastructure library, this class
/// lives here and not in Domain; domain entities refer to the user only by <c>UserId</c>.
/// </summary>
public sealed class ApplicationUser : IdentityUser<Guid>
{
    public string? FullName { get; set; }

    /// <summary>The company a user in the CompanyAdmin role belongs to; empty for other roles.</summary>
    public Guid? CompanyId { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
