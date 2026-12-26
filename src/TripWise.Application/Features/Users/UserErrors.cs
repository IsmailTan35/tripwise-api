using TripWise.Application.Common.Results;

namespace TripWise.Application.Features.Users;

public static class UserErrors
{
    public static readonly AppError CompanyRequired = AppError.BusinessRule(
        "user.company_required",
        "CompanyAdmin rolü için kullanıcı önce bir firmaya bağlanmalıdır (PUT /api/admin/users/{id}/company).");

    public static readonly AppError CannotDemoteSelf = AppError.BusinessRule(
        "user.cannot_demote_self",
        "Kendi Admin rolünüzü kaldıramazsınız.");

    public static readonly AppError CannotDisableSelf = AppError.BusinessRule(
        "user.cannot_disable_self",
        "Kendi hesabınızı devre dışı bırakamazsınız.");

    public static AppError NotFound(Guid id) => AppError.NotFound("user.not_found", $"Kullanıcı bulunamadı: {id}");

    public static AppError CompanyNotFound(Guid companyId) =>
        AppError.NotFound("user.company_not_found", $"Firma bulunamadı: {companyId}");
}
