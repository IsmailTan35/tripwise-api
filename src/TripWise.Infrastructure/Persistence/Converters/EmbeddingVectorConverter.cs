using Microsoft.Data.SqlTypes;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace TripWise.Infrastructure.Persistence.Converters;

/// <summary>
/// Alan katmanındaki <c>ReadOnlyMemory&lt;float&gt;</c> ile SQL Server 2025'in <c>vector</c> türünü taşıyan
/// <c>SqlVector&lt;float&gt;</c> arasındaki köprü. Böylece Domain, SqlClient paketine bağımlı olmaz.
/// </summary>
internal sealed class EmbeddingVectorConverter() : ValueConverter<ReadOnlyMemory<float>, SqlVector<float>>(
    value => new SqlVector<float>(value),
    value => value.Memory);
