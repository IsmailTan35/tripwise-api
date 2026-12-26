using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace TripWise.Api.Common.OpenApi;

/// <summary>OpenAPI belgesine "Bearer" güvenlik şemasını ekler; Swagger arayüzündeki "Authorize" düğmesi bundan gelir.</summary>
internal sealed class BearerSecuritySchemeTransformer : IOpenApiDocumentTransformer
{
    public const string SchemeName = JwtBearerDefaults.AuthenticationScheme;

    public Task TransformAsync(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
    {
        document.Info = new OpenApiInfo
        {
            Title = "TripWise API",
            Version = "v1",
            Description = "Otobüs biletleme API'si ve AI seyahat asistanı.",
        };

        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
        document.Components.SecuritySchemes[SchemeName] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            BearerFormat = "JWT",
            In = ParameterLocation.Header,
            Description = "Giriş uç noktasından alınan erişim belirteci (başına 'Bearer' yazmadan).",
        };

        return Task.CompletedTask;
    }
}
