namespace TripWise.Application.Features.Stations;

/// <summary>Station response. DTOs are written as "record"s: immutable and serialized to JSON in camelCase.</summary>
public sealed record StationDto(Guid Id, string City, string Name);
