using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace TripWise.Api.Common.OpenApi;

/// <summary>
/// Writes <c>type: string</c> into enum schemas. For an enum serialized by name, the generator emits the value list
/// (<c>enum: ["Draft", ...]</c>) but leaves the type empty; without a type, some client generators treat the field as
/// <c>unknown</c>. The value sent in JSON is a string anyway; the document says so explicitly.
/// </summary>
internal sealed class StringEnumSchemaTransformer : IOpenApiSchemaTransformer
{
    public Task TransformAsync(OpenApiSchema schema, OpenApiSchemaTransformerContext context, CancellationToken cancellationToken)
    {
        // For Nullable<T>, the inner type is inspected (e.g. the optional "status" filter in the query).
        var type = Nullable.GetUnderlyingType(context.JsonTypeInfo.Type) ?? context.JsonTypeInfo.Type;

        if (type.IsEnum && schema.Enum is { Count: > 0 })
        {
            // The existing "nullable" flag is preserved.
            schema.Type = JsonSchemaType.String | ((schema.Type ?? 0) & JsonSchemaType.Null);
        }

        return Task.CompletedTask;
    }
}
