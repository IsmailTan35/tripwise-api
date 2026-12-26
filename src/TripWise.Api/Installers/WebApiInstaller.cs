using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Cors.Infrastructure;
using TripWise.Api.Common.Errors;
using TripWise.Api.Common.Validation;
using TripWise.Application.Common.DependencyInjection;

namespace TripWise.Api.Installers;

/// <summary>Controllers, JSON settings, ProblemDetails, the validation filter and CORS.</summary>
internal sealed class WebApiInstaller : IServiceInstaller
{
    public const string WebCorsPolicy = "web";
    public const string CorsOriginsKey = "Cors:AllowedOrigins";

    public void Install(IServiceCollection services, IConfiguration configuration)
    {
        services
            .AddControllers(options => options.Filters.Add<FluentValidationFilter>())
            .ConfigureApiBehaviorOptions(options => options.InvalidModelStateResponseFactory = ValidationProblemResponse.Create)
            .AddJsonOptions(options =>
            {
                // Enums are sent in JSON as names, not numbers ("Confirmed"); the client type stays readable.
                options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
            });

        // All error responses are in RFC 9457 ProblemDetails format (application/problem+json).
        services.AddProblemDetails();
        services.AddExceptionHandler<GlobalExceptionHandler>();

        // The frontend (tripwise-next-web) calls from a different origin; the allowed origins are read from configuration.
        services.AddCors();
        services.AddOptions<CorsOptions>().Configure<IConfiguration>((cors, config) =>
        {
            var origins = config.GetSection(CorsOriginsKey).Get<string[]>() ?? [];

            cors.AddPolicy(WebCorsPolicy, policy => policy
                .WithOrigins(origins)
                .AllowAnyHeader()
                .AllowAnyMethod()
                .AllowCredentials());
        });
    }
}
