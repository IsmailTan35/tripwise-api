using Microsoft.Data.SqlTypes;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace TripWise.Infrastructure.Persistence.Converters;

/// <summary>
/// The bridge between <c>ReadOnlyMemory&lt;float&gt;</c> in the domain layer and <c>SqlVector&lt;float&gt;</c>, which
/// carries SQL Server 2025's <c>vector</c> type. This way Domain does not depend on the SqlClient package.
/// </summary>
internal sealed class EmbeddingVectorConverter() : ValueConverter<ReadOnlyMemory<float>, SqlVector<float>>(
    value => new SqlVector<float>(value),
    value => value.Memory);
