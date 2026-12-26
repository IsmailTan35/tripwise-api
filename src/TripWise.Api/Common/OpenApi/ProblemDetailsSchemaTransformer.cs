using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using TripWise.Api.Common.Errors;

namespace TripWise.Api.Common.OpenApi;

/// <summary>
/// <c>ProblemDetails</c> şemasına, yanıtta zaten dönen iki alanı ekler: <c>code</c> ve <c>traceId</c>. Bu alanlar
/// sınıfın özelliği değil, <c>Extensions</c> sözlüğünün girdileridir; şema üreticisi sözlüğün içini göremez, bu yüzden
/// belgeye elle yazılır. Yanıtın kendisi değişmez; yalnızca belge gerçeğe uyar ve istemci tipleri alanları tanır.
/// </summary>
internal sealed class ProblemDetailsSchemaTransformer : IOpenApiSchemaTransformer
{
    public const string TraceIdKey = "traceId";

    public Task TransformAsync(OpenApiSchema schema, OpenApiSchemaTransformerContext context, CancellationToken cancellationToken)
    {
        // ValidationProblemDetails de ProblemDetails'ten türer; ikisi de aynı alanları taşır.
        if (!typeof(ProblemDetails).IsAssignableFrom(context.JsonTypeInfo.Type))
        {
            return Task.CompletedTask;
        }

        schema.Properties ??= new Dictionary<string, IOpenApiSchema>();

        schema.Properties[ProblemDetailsExtensions.CodeKey] = new OpenApiSchema
        {
            Type = JsonSchemaType.String,
            Description = "Makinece okunur hata kodu (ör. \"reservation.seats_unavailable\"). İstemci dallanmayı buna göre yapar. "
                + "Çatının kendi ürettiği gövdesiz yanıtlarda (ör. belirteçsiz 401) bulunmayabilir.",
        };

        schema.Properties[TraceIdKey] = new OpenApiSchema
        {
            Type = JsonSchemaType.String,
            Description = "İsteğin iz kimliği (W3C trace id). Günlüklerde ve izlerde aynı değerle aranır; destek kaydına eklenir.",
        };

        return Task.CompletedTask;
    }
}
