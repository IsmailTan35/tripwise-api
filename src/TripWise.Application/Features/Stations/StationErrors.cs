using TripWise.Application.Common.Results;

namespace TripWise.Application.Features.Stations;

/// <summary>The errors this feature can return live in one place; the codes have the form "feature.error".</summary>
public static class StationErrors
{
    public static AppError NotFound(Guid id) => AppError.NotFound("station.not_found", $"Durak bulunamadı: {id}");
}
