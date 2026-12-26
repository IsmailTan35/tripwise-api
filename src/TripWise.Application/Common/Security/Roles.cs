namespace TripWise.Application.Common.Security;

/// <summary>Rol adları. Veritabanındaki AspNetRoles satırları ve JWT'deki "role" talepleri bu değerleri taşır.</summary>
public static class Roles
{
    public const string Passenger = "Passenger";

    /// <summary>Firma yöneticisi: yalnızca kendi firmasının kayıtlarını yönetir.</summary>
    public const string CompanyAdmin = "CompanyAdmin";

    public const string Admin = "Admin";

    public static readonly IReadOnlyList<string> All = [Passenger, CompanyAdmin, Admin];
}
