using TripWise.Application.Common.Results;

namespace TripWise.Application.Features.Trips;

public static class TripErrors
{
    public static AppError NotFound(Guid id) => AppError.NotFound("trip.not_found", $"Sefer bulunamadı: {id}");

    public static AppError RouteNotFound(Guid id) => AppError.NotFound("trip.route_not_found", $"Güzergâh bulunamadı: {id}");

    public static AppError BusNotFound(Guid id) => AppError.NotFound("trip.bus_not_found", $"Otobüs bulunamadı: {id}");

    public static AppError InactiveRouteOrBus() =>
        AppError.BusinessRule("trip.inactive_route_or_bus", "Pasif güzergâh ya da otobüse sefer planlanamaz.");

    public static AppError DepartureInPast() =>
        AppError.BusinessRule("trip.departure_in_past", "Kalkış zamanı gelecekte olmalıdır.");

    public static AppError BusOverlap(DateTime otherDepartureUtc) => AppError.Conflict(
        "trip.bus_overlap",
        $"Otobüs bu saat aralığında başka bir seferde (kalkış: {otherDepartureUtc:yyyy-MM-dd HH:mm} UTC).");

    public static AppError NotEditable() =>
        AppError.BusinessRule("trip.not_editable", "Yalnızca planlı (Scheduled) sefer güncellenebilir.");

    public static AppError HasSoldSeats() => AppError.Conflict(
        "trip.has_sold_seats",
        "Satılmış ya da tutulan koltuğu veya rezervasyonu olan sefer silinemez; seferi iptal edin.");
}
