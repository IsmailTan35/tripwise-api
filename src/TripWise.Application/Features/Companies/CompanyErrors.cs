using TripWise.Application.Common.Results;

namespace TripWise.Application.Features.Companies;

public static class CompanyErrors
{
    public static AppError NotFound(Guid id) => AppError.NotFound("company.not_found", $"Firma bulunamadı: {id}");

    public static AppError SlugTaken(string slug) =>
        AppError.Conflict("company.slug_taken", $"Bu kısa ad başka bir firmada kullanılıyor: {slug}");

    public static AppError InUse() => AppError.Conflict(
        "company.in_use",
        "Otobüsü, güzergâhı ya da kullanıcısı olan firma silinemez; firmayı pasife alın.");

    public static AppError OnlyAdminCanChangeStatus() =>
        AppError.Forbidden("company.status_admin_only", "Firmayı yalnızca Admin etkinleştirebilir ya da pasife alabilir.");
}
