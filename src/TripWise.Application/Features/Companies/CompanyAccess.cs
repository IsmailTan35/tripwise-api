using TripWise.Application.Common.Results;
using TripWise.Application.Common.Security;

namespace TripWise.Application.Features.Companies;

/// <summary>
/// Yönetim uç noktalarının firma kapsamı denetimi. Rol denetimi (<c>[Authorize(Policy = CompanyStaff)]</c>) yalnızca
/// kapıdır; "bu kayıt hangi firmanın?" sorusu burada yanıtlanır. Kapsam her zaman doğrulanmış belirteçteki
/// <c>company_id</c> talebinden gelir, istek gövdesinden ya da sorgu dizgesinden değil.
/// </summary>
internal static class CompanyAccess
{
    public static AppError Forbidden() =>
        AppError.Forbidden("company.forbidden", "Bu firmanın kayıtlarını yönetme yetkiniz yok.");

    /// <summary>Kullanıcı bu firmanın kaydını yönetebilir mi? Yönetemezse hata, yönetebilirse null.</summary>
    public static AppError? Check(ICurrentUser user, Guid companyId) =>
        user.CanManageCompany(companyId) ? null : Forbidden();

    /// <summary>
    /// Liste sorgularının firma süzgeci. Admin: istediği firma ya da hepsi (null). CompanyAdmin: her zaman kendi
    /// firması; başka bir firmayı isterse 403.
    /// </summary>
    public static Result<Guid?> ListScope(ICurrentUser user, Guid? requestedCompanyId)
    {
        if (user.IsInRole(Roles.Admin))
        {
            return Result.Success(requestedCompanyId);
        }

        if (user.CompanyId is not { } ownCompanyId || (requestedCompanyId is not null && requestedCompanyId != ownCompanyId))
        {
            return Forbidden();
        }

        return Result.Success<Guid?>(ownCompanyId);
    }
}
