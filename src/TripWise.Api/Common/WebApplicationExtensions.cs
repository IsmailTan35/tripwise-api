using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Serilog;
using Serilog.Events;
using TripWise.Api.Common.Health;
using TripWise.Api.Installers;
using TripWise.Infrastructure;

namespace TripWise.Api.Common;

internal static class WebApplicationExtensions
{
    /// <summary>
    /// The HTTP request pipeline. Order matters: each middleware wraps the next one (like an Express/Koa middleware chain).
    /// </summary>
    public static WebApplication UseTripWisePipeline(this WebApplication app)
    {
        // Outermost: one structured log line per request (method, path, status code, duration).
        // It sits outside the error handler so that it sees the final status code sent to the client (e.g. 422).
        app.UseSerilogRequestLogging(options =>
        {
            options.GetLevel = (httpContext, _, exception) =>
                exception is not null || httpContext.Response.StatusCode >= StatusCodes.Status500InternalServerError
                    ? LogEventLevel.Error
                    : httpContext.Request.Path.StartsWithSegments("/health", StringComparison.OrdinalIgnoreCase)
                        ? LogEventLevel.Verbose
                        : LogEventLevel.Information;
        });

        // Converts an exception thrown from any layer below into ProblemDetails.
        app.UseExceptionHandler();

        // Also turns bodyless error responses (401, 403, 404...) into ProblemDetails.
        app.UseStatusCodePages();

        app.UseCors(WebApiInstaller.WebCorsPolicy);
        app.UseAuthentication();
        app.UseAuthorization();

        // Rate limit: only endpoints carrying [EnableRateLimiting] (login, register, refresh) are limited.
        app.UseRateLimiter();

        app.MapControllers();

        // live: is the process up (does not check dependencies). ready: are dependencies such as SQL Server and Redis ready.
        app.MapHealthChecks("/health/live", new HealthCheckOptions
        {
            Predicate = _ => false,
            ResponseWriter = HealthResponseWriter.WriteAsync,
        });
        app.MapHealthChecks("/health/ready", new HealthCheckOptions
        {
            Predicate = check => check.Tags.Contains(HealthTags.Ready),
            ResponseWriter = HealthResponseWriter.WriteAsync,
        });

        // OpenAPI document: /openapi/v1.json. The Swagger UI reads this document: /swagger.
        app.MapOpenApi();
        app.UseSwaggerUI(options =>
        {
            options.SwaggerEndpoint("/openapi/v1.json", "TripWise API v1");
            options.DocumentTitle = "TripWise API";
            options.EnablePersistAuthorization();
        });

        return app;
    }
}
