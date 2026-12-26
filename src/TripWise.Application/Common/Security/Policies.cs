namespace TripWise.Application.Common.Security;

/// <summary>
/// Yetkilendirme politikası adları. Controller'larda <c>[Authorize(Policy = Policies.AdminOnly)]</c> biçiminde
/// kullanılır. Politikaların tanımı Api katmanındaki <c>AuthenticationInstaller</c> içindedir.
/// </summary>
public static class Policies
{
    /// <summary>Giriş yapmış herhangi bir kullanıcı.</summary>
    public const string Authenticated = "Authenticated";

    /// <summary>Yalnızca Admin.</summary>
    public const string AdminOnly = "AdminOnly";

    /// <summary>
    /// CompanyAdmin ya da Admin. Rol denetimi yalnızca kapıdır: CompanyAdmin'in <b>hangi</b> firmanın
    /// kaydına dokunabildiği ayrıca <see cref="ICurrentUser.CanManageCompany"/> ile denetlenmelidir.
    /// </summary>
    public const string CompanyStaff = "CompanyStaff";
}
