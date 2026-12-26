using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using TripWise.Api.Common.Errors;

namespace TripWise.Api.Common.OpenApi;

/// <summary>
/// Adds to the <c>ProblemDetails</c> schema two fields the response already returns: <c>code</c> and <c>traceId</c>. They are
/// not properties of the class but entries of the <c>Extensions</c> dictionary; the schema generator cannot see inside it, so
/// they are written into the document by hand. The response is unchanged; the document just matches reality and client types know the fields.
/// </summary>
internal sealed class ProblemDetailsSchemaTransformer : IOpenApiSchemaTransformer
{
    public const string TraceIdKey = "traceId";

    public Task TransformAsync(OpenApiSchema schema, OpenApiSchemaTransformerContext context, CancellationToken cancellationToken)
    {
        // ValidationProblemDetails also derives from ProblemDetails; both carry the same fields.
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
