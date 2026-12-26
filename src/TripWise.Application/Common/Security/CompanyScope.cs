using TripWise.Application.Common.Results;

namespace TripWise.Application.Common.Security;

/// <summary>
/// Firma kapsamı: <c>CompanyAdmin</c> yalnızca kendi firmasının kaynaklarına dokunabilir, <c>Admin</c> hepsine.
/// Rol politikaları (<see cref="Policies"/>) "bu rol bu uç noktaya girebilir mi" sorusunu yanıtlar; buradaki
/// yardımcılar ise "bu kullanıcı <b>bu firmanın</b> kaydına dokunabilir mi" sorusunu. İkisi birlikte kullanılır.
/// </summary>
/// <example>
/// Serviste (kaynak veritabanından yüklendikten sonra):
/// <code>
/// var scope = currentUser.EnsureCanManageCompany(bus.CompanyId);
/// if (scope.IsFailure) return scope.Error;
/// </code>
/// Liste/rapor sorgusunda:
/// <code>
/// var filter = currentUser.ResolveCompanyFilter(query.CompanyId);
/// if (filter.IsFailure) return filter.Error;
/// if (filter.Value is { } companyId) trips = trips.Where(t => t.CompanyId == companyId);
/// </code>
/// Firma kimliği yolun içindeyse controller'da tek satır:
/// <code>[Authorize(Policy = CompanyScope.PolicyName)]  // yol: api/admin/companies/{companyId:guid}/buses</code>
/// </example>
public static class CompanyScope
{
    /// <summary>
    /// Yoldaki <c>{companyId}</c> değerine göre firma kapsamını denetleyen politika. Giriş yoksa 401, firma
    /// kullanıcının değilse 403 döner. Yolda <c>companyId</c> yoksa güvenli tarafta kalır ve reddeder.
    /// </summary>
    public const string PolicyName = "CompanyScope";

    /// <summary><see cref="PolicyName"/> politikasının okuduğu yol parametresinin adı.</summary>
    public const string RouteParameter = "companyId";

    public static readonly AppError Forbidden = AppError.Forbidden(
        "company.forbidden",
        "Bu firmanın kayıtlarını yönetme yetkiniz yok.");

    /// <summary>
    /// Kullanıcı bu firmayı yönetebiliyorsa başarı, yönetemiyorsa 403'e çevrilen hata döner.
    /// <see cref="ICurrentUser.CanManageCompany"/> çağrısının <c>Result</c> döndüren biçimidir.
    /// </summary>
    // "this ICurrentUser": uzantı metodu (extension method). currentUser.EnsureCanManageCompany(id) diye çağrılır;
    // arayüze metot eklemeden davranış kazandırır (TypeScript'te karşılığı yok, en yakını yardımcı fonksiyon).
    public static Result EnsureCanManageCompany(this ICurrentUser user, Guid companyId)
    {
        ArgumentNullException.ThrowIfNull(user);
        return user.CanManageCompany(companyId) ? Result.Success() : Forbidden;
    }

    /// <summary>
    /// Liste ve rapor sorgularında uygulanacak firma süzgecini belirler.
    /// <list type="bullet">
    /// <item><c>Admin</c>: istediği firmayı süzer; <paramref name="requestedCompanyId"/> boşsa süzgeç yoktur (null döner).</item>
    /// <item><c>CompanyAdmin</c>: her zaman kendi firması döner; başka bir firma isterse hata.</item>
    /// <item>Diğerleri: hata.</item>
    /// </list>
    /// </summary>
    public static Result<Guid?> ResolveCompanyFilter(this ICurrentUser user, Guid? requestedCompanyId = null)
    {
        ArgumentNullException.ThrowIfNull(user);

        if (user.IsInRole(Roles.Admin))
        {
            return Result.Success(requestedCompanyId);
        }

        if (user.IsInRole(Roles.CompanyAdmin)
            && user.CompanyId is { } ownCompanyId
            && (requestedCompanyId is null || requestedCompanyId == ownCompanyId))
        {
            return Result.Success<Guid?>(ownCompanyId);
        }

        return Forbidden;
    }
}
