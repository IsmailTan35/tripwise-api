namespace TripWise.Application.Common.Security;

/// <summary>
/// İsteği yapan kullanıcı. Servisler HttpContext'e değil bu arayüze bağlanır; böylece Application katmanı
/// ASP.NET'i tanımaz ve testte sahte bir kullanıcı verilebilir.
/// </summary>
public interface ICurrentUser
{
    bool IsAuthenticated { get; }

    /// <summary>Giriş yapılmamışsa null.</summary>
    Guid? UserId { get; }

    string? Email { get; }

    IReadOnlyCollection<string> Roles { get; }

    /// <summary>Kullanıcı bir firmaya bağlıysa (CompanyAdmin) o firmanın kimliği.</summary>
    Guid? CompanyId { get; }

    bool IsInRole(string role);

    /// <summary>Admin her firmayı, CompanyAdmin yalnızca kendi firmasını yönetebilir.</summary>
    bool CanManageCompany(Guid companyId);

    /// <summary>Kullanıcı kimliğini döner; giriş yapılmamışsa hata fırlatır. [Authorize] olan uç noktalarda kullanılır.</summary>
    Guid RequireUserId();
}
