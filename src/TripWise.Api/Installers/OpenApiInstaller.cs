using System.Text.Json.Serialization;
using TripWise.Api.Common.OpenApi;
using TripWise.Application.Common.DependencyInjection;

namespace TripWise.Api.Installers;

/// <summary>
/// OpenAPI belgesi ASP.NET Core'un yerleşik üreticisiyle (Microsoft.AspNetCore.OpenApi) çıkarılır;
/// Swashbuckle yalnızca belgeyi gösteren Swagger arayüzü için kullanılır.
/// </summary>
internal sealed class OpenApiInstaller : IServiceInstaller
{
    public const string DocumentName = "v1";

    public void Install(IServiceCollection services, IConfiguration configuration)
    {
        services.AddOpenApi(DocumentName, options =>
        {
            options.AddDocumentTransformer<BearerSecuritySchemeTransformer>();
            options.AddOperationTransformer<AuthorizeOperationTransformer>();
            options.AddSchemaTransformer<ProblemDetailsSchemaTransformer>();
            options.AddSchemaTransformer<StringEnumSchemaTransformer>();
        });

        // ASP.NET Core iki ayrı JSON ayarı tutar: controller yanıtları Mvc.JsonOptions ile yazılır (WebApiInstaller
        // orada enum adlarını açar), OpenAPI üreticisi ise şemaları Http.Json.JsonOptions ayarından çıkarır. İkincisine
        // dokunulmadığı için enumlar belgede "integer" görünüyor, yanıtta ise adlarıyla ("Confirmed") gidiyordu.
        // Aynı dönüştürücü buraya da eklenir; belge gerçeği söyler: { "enum": ["Draft", "PendingPayment", ...] }.
        // Controller yanıtlarının biçimi değişmez (onlar zaten adla gidiyordu).
        services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
    }
}
