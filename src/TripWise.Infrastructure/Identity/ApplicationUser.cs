using Microsoft.AspNetCore.Identity;

namespace TripWise.Infrastructure.Identity;

/// <summary>
/// Uygulama kullanıcısı. ASP.NET Core Identity'nin kullanıcı sınıfından türer (e-posta, parola özeti,
/// kilitlenme sayaçları oradan gelir); anahtar türü Guid'dir. Identity bir altyapı kütüphanesi olduğu için
/// bu sınıf Domain'de değil buradadır; alan varlıkları kullanıcıyı yalnızca <c>UserId</c> ile gösterir.
/// </summary>
public sealed class ApplicationUser : IdentityUser<Guid>
{
    public string? FullName { get; set; }

    /// <summary>CompanyAdmin rolündeki kullanıcının bağlı olduğu firma; diğer rollerde boştur.</summary>
    public Guid? CompanyId { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
