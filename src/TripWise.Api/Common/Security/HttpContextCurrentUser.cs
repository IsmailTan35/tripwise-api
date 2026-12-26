using System.Security.Claims;
using TripWise.Application.Common.Security;

namespace TripWise.Api.Common.Security;

/// <summary>
/// The HTTP-request-based implementation of <see cref="ICurrentUser"/>: reads its values from the claims of the validated JWT.
/// </summary>
internal sealed class HttpContextCurrentUser(IHttpContextAccessor httpContextAccessor) : ICurrentUser
{
    private ClaimsPrincipal? Principal => httpContextAccessor.HttpContext?.User;

    public bool IsAuthenticated => Principal?.Identity?.IsAuthenticated ?? false;

    public Guid? UserId => ParseGuid(TripWiseClaimTypes.UserId);

    public string? Email => Principal?.FindFirstValue(TripWiseClaimTypes.Email);

    public IReadOnlyCollection<string> Roles =>
        Principal?.FindAll(TripWiseClaimTypes.Role).Select(claim => claim.Value).ToArray() ?? [];

    public Guid? CompanyId => ParseGuid(TripWiseClaimTypes.CompanyId);

    public bool IsInRole(string role) => Principal?.IsInRole(role) ?? false;

    public bool CanManageCompany(Guid companyId) =>
        IsInRole(Application.Common.Security.Roles.Admin)
        || (IsInRole(Application.Common.Security.Roles.CompanyAdmin) && CompanyId == companyId);

    public Guid RequireUserId() =>
        UserId ?? throw new InvalidOperationException("Bu işlem giriş yapmış kullanıcı gerektirir; uç noktada [Authorize] eksik olabilir.");

    private Guid? ParseGuid(string claimType) =>
        Guid.TryParse(Principal?.FindFirstValue(claimType), out var value) ? value : null;
}
