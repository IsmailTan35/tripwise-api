using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace TripWise.Infrastructure.Persistence.Converters;

/// <summary>
/// SQL Server'ın datetime2 türü saat dilimi bilgisi taşımaz; okunan değer "türü belirsiz" gelir ve JSON'a
/// "Z" eki olmadan yazılır (istemci bunu yerel saat sanar). Bu dönüştürücü okunan her değeri UTC olarak işaretler.
/// </summary>
internal sealed class UtcDateTimeConverter() : ValueConverter<DateTime, DateTime>(
    value => value,
    value => DateTime.SpecifyKind(value, DateTimeKind.Utc));
