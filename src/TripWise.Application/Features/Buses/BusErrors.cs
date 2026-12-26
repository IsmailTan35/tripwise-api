using TripWise.Application.Common.Results;

namespace TripWise.Application.Features.Buses;

public static class BusErrors
{
    public static AppError NotFound(Guid id) => AppError.NotFound("bus.not_found", $"Otobüs bulunamadı: {id}");

    public static AppError CompanyNotFound(Guid id) => AppError.NotFound("bus.company_not_found", $"Firma bulunamadı: {id}");

    public static AppError PlateTaken(string plate) =>
        AppError.Conflict("bus.plate_taken", $"Bu plaka başka bir otobüste kayıtlı: {plate}");

    public static AppError UnknownAmenities(IEnumerable<string> codes) => AppError.Validation(
        new Dictionary<string, string[]> { ["amenityCodes"] = [$"Bilinmeyen olanak kodu: {string.Join(", ", codes)}"] });

    public static AppError InvalidLayout() => AppError.Validation(
        new Dictionary<string, string[]> { ["layout"] = [$"Düzen {BusLayoutCodes.TwoPlusOne} ya da {BusLayoutCodes.TwoPlusTwo} olmalıdır."] });

    public static AppError InUse() =>
        AppError.Conflict("bus.in_use", "Seferi olan otobüs silinemez; otobüsü pasife alın.");
}
