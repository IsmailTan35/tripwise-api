namespace TripWise.Application.Common.Security;

/// <summary>Role names. The AspNetRoles rows in the database and the "role" claims in the JWT carry these values.</summary>
public static class Roles
{
    public const string Passenger = "Passenger";

    /// <summary>Company administrator: manages only their own company's records.</summary>
    public const string CompanyAdmin = "CompanyAdmin";

    public const string Admin = "Admin";

    public static readonly IReadOnlyList<string> All = [Passenger, CompanyAdmin, Admin];
}
