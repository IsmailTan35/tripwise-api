namespace TripWise.Application.Common.Security;

/// <summary>JWT içindeki talep (claim) adları. Belirteci üreten ve okuyan taraf aynı sabitleri kullanır.</summary>
public static class TripWiseClaimTypes
{
    public const string UserId = "sub";
    public const string Email = "email";
    public const string Name = "name";
    public const string Role = "role";
    public const string CompanyId = "company_id";
}
