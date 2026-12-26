namespace TripWise.Application.Common.Security;

/// <summary>
/// Authorization policy names. Used in controllers as <c>[Authorize(Policy = Policies.AdminOnly)]</c>.
/// The policies are defined in <c>AuthenticationInstaller</c> in the Api layer.
/// </summary>
public static class Policies
{
    /// <summary>Any signed-in user.</summary>
    public const string Authenticated = "Authenticated";

    /// <summary>Admin only.</summary>
    public const string AdminOnly = "AdminOnly";

    /// <summary>
    /// CompanyAdmin or Admin. The role check is only the gate: <b>which</b> company's records a CompanyAdmin
    /// may touch must be checked separately with <see cref="ICurrentUser.CanManageCompany"/>.
    /// </summary>
    public const string CompanyStaff = "CompanyStaff";
}
