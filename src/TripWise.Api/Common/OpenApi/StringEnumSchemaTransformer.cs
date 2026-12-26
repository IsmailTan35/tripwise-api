using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace TripWise.Api.Common.OpenApi;

/// <summary>
/// Enum şemalarına <c>type: string</c> yazar. Üretici, adıyla serileşen enum için değer listesini
/// (<c>enum: ["Draft", ...]</c>) çıkarır ama türü boş bırakır; tür yazılmayınca bazı istemci üreticileri alanı
/// <c>unknown</c> sayar. JSON'da giden değer zaten metindir; belge bunu açıkça söyler.
/// </summary>
internal sealed class StringEnumSchemaTransformer : IOpenApiSchemaTransformer
{
    public Task TransformAsync(OpenApiSchema schema, OpenApiSchemaTransformerContext context, CancellationToken cancellationToken)
    {
        // Nullable<T> ise içteki tipe bakılır (ör. sorgudaki isteğe bağlı "status" süzgeci).
        var type = Nullable.GetUnderlyingType(context.JsonTypeInfo.Type) ?? context.JsonTypeInfo.Type;

        if (type.IsEnum && schema.Enum is { Count: > 0 })
        {
            // Var olan "null olabilir" bayrağı korunur.
            schema.Type = JsonSchemaType.String | ((schema.Type ?? 0) & JsonSchemaType.Null);
        }

        return Task.CompletedTask;
    }
}
