using System.Text.Json.Serialization;
using TripWise.Api.Common.OpenApi;
using TripWise.Application.Common.DependencyInjection;

namespace TripWise.Api.Installers;

/// <summary>
/// The OpenAPI document is produced by ASP.NET Core's built-in generator (Microsoft.AspNetCore.OpenApi);
/// Swashbuckle is used only for the Swagger UI that displays the document.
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

        // ASP.NET Core keeps two separate JSON settings: controller responses are written with Mvc.JsonOptions (WebApiInstaller
        // enables enum names there), while the OpenAPI generator derives schemas from the Http.Json.JsonOptions setting. Because
        // the latter was untouched, enums showed up as "integer" in the document but were sent by name ("Confirmed") in responses.
        // The same converter is added here too; the document tells the truth: { "enum": ["Draft", "PendingPayment", ...] }.
        // The format of controller responses does not change (they were already sent by name).
        services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
    }
}
