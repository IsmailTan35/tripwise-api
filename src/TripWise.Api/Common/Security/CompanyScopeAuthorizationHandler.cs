using Microsoft.AspNetCore.Authorization;
using TripWise.Application.Common.Security;

namespace TripWise.Api.Common.Security;

/// <summary>"Kullanıcı bu firmayı yönetebilmeli" koşulu. Hangi firma olduğu, denetlenen kaynaktan okunur.</summary>
internal sealed class CompanyScopeRequirement : IAuthorizationRequirement;

/// <summary>
/// Kaynak tabanlı yetkilendirme (resource-based authorization): rol politikaları yalnızca kullanıcıya bakar,
/// bu işleyici ise kullanıcı ile <b>kaynağı</b> (firma kimliği) birlikte değerlendirir. İki biçimde çalışır:
/// <list type="bullet">
/// <item><c>[Authorize(Policy = CompanyScope.PolicyName)]</c>: kaynak HTTP isteğidir; firma yoldaki
/// <c>{companyId}</c> değerinden okunur.</item>
/// <item><c>IAuthorizationService.AuthorizeAsync(User, companyId, CompanyScope.PolicyName)</c>: kaynak doğrudan
/// firma kimliğidir (ör. kayıt veritabanından yüklendikten sonra).</item>
/// </list>
/// Koşul sağlanmazsa hiçbir şey yapılmaz; ASP.NET bunu ret sayar (giriş yoksa 401, varsa 403).
/// </summary>
internal sealed class CompanyScopeAuthorizationHandler(ICurrentUser currentUser) : AuthorizationHandler<CompanyScopeRequirement>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, CompanyScopeRequirement requirement)
    {
        // "switch ifadesi" + desen eşleme: kaynağın türüne göre firma kimliği çıkarılır.
        Guid? companyId = context.Resource switch
        {
            Guid id => id,
            HttpContext http when Guid.TryParse(http.GetRouteValue(CompanyScope.RouteParameter)?.ToString(), out var id) => id,
            _ => null,
        };

        // Kural tek yerde durur: Admin her firmayı, CompanyAdmin yalnızca kendi firmasını yönetir.
        if (companyId is { } value && currentUser.CanManageCompany(value))
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}
