using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace TripWise.Infrastructure.Persistence.Converters;

/// <summary>
/// SQL Server's datetime2 type carries no time zone information; a value read comes back with "unspecified kind" and is
/// written to JSON without the "Z" suffix (the client takes it for local time). This converter marks every value read as UTC.
/// </summary>
internal sealed class UtcDateTimeConverter() : ValueConverter<DateTime, DateTime>(
    value => value,
    value => DateTime.SpecifyKind(value, DateTimeKind.Utc));
