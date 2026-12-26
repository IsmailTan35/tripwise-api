using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Cors.Infrastructure;
using TripWise.Api.Common.Errors;
using TripWise.Api.Common.Validation;
using TripWise.Application.Common.DependencyInjection;

namespace TripWise.Api.Installers;

/// <summary>Controller'lar, JSON ayarları, ProblemDetails, doğrulama süzgeci ve CORS.</summary>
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
                // Enum'lar JSON'da sayı değil ad olarak gider ("Confirmed"); istemci tipi okunaklı olur.
                options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
            });

        // Tüm hata yanıtları RFC 9457 ProblemDetails biçimindedir (application/problem+json).
        services.AddProblemDetails();
        services.AddExceptionHandler<GlobalExceptionHandler>();

        // Arayüz (tripwise-next-web) farklı bir kökenden (origin) çağırır; izinli kökenler ayardan okunur.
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
