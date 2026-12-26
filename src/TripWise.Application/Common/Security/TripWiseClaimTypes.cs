namespace TripWise.Application.Common.Security;

/// <summary>Claim names inside the JWT. The side that issues the token and the side that reads it use the same constants.</summary>
public static class TripWiseClaimTypes
{
    public const string UserId = "sub";
    public const string Email = "email";
    public const string Name = "name";
    public const string Role = "role";
    public const string CompanyId = "company_id";
}
