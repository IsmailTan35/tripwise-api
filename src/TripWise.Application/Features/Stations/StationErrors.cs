using TripWise.Application.Common.Results;

namespace TripWise.Application.Features.Stations;

/// <summary>Bu özelliğin döndürebileceği hatalar tek yerde durur; kodlar "ozellik.hata" biçimindedir.</summary>
public static class StationErrors
{
    public static AppError NotFound(Guid id) => AppError.NotFound("station.not_found", $"Durak bulunamadı: {id}");
}
