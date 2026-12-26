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
        });
    }
}
