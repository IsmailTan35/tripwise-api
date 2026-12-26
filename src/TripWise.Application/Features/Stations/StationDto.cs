namespace TripWise.Application.Features.Stations;

/// <summary>Durak yanıtı. DTO'lar "record" olarak yazılır: değiştirilemez ve JSON'a camelCase çevrilir.</summary>
public sealed record StationDto(Guid Id, string City, string Name);
