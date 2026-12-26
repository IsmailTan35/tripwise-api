using TripWise.Application.Common.Results;

namespace TripWise.Application.Features.Routes;

public static class RouteErrors
{
    public static AppError NotFound(Guid id) => AppError.NotFound("route.not_found", $"Güzergâh bulunamadı: {id}");

    public static AppError CompanyNotFound(Guid id) => AppError.NotFound("route.company_not_found", $"Firma bulunamadı: {id}");

    public static AppError CodeTaken(string code) =>
        AppError.Conflict("route.code_taken", $"Bu kod firmanın başka bir güzergâhında kullanılıyor: {code}");

    public static AppError UnknownStations(IEnumerable<Guid> ids) => AppError.Validation(
        new Dictionary<string, string[]> { ["stops"] = [$"Bilinmeyen ya da pasif durak: {string.Join(", ", ids)}"] });

    public static AppError InUse() =>
        AppError.Conflict("route.in_use", "Seferi olan güzergâh silinemez; güzergâhı pasife alın.");
}
