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
    /// HTTP istek hattı. Sıra önemlidir: her ara katman bir sonrakini sarar (Express/Koa middleware zinciri gibi).
    /// </summary>
    public static WebApplication UseTripWisePipeline(this WebApplication app)
    {
        // En dışta: istek başına tek satır yapılandırılmış günlük (yöntem, yol, durum kodu, süre).
        // Hata işleyicinin dışında durur ki istemciye giden son durum kodunu (ör. 422) görsün.
        app.UseSerilogRequestLogging(options =>
        {
            options.GetLevel = (httpContext, _, exception) =>
                exception is not null || httpContext.Response.StatusCode >= StatusCodes.Status500InternalServerError
                    ? LogEventLevel.Error
                    : httpContext.Request.Path.StartsWithSegments("/health", StringComparison.OrdinalIgnoreCase)
                        ? LogEventLevel.Verbose
                        : LogEventLevel.Information;
        });

        // Aşağıdaki herhangi bir katmandan çıkan exception'ı ProblemDetails'e çevirir.
        app.UseExceptionHandler();

        // Gövdesiz hata yanıtlarını (401, 403, 404...) da ProblemDetails yapar.
        app.UseStatusCodePages();

        app.UseCors(WebApiInstaller.WebCorsPolicy);
        app.UseAuthentication();
        app.UseAuthorization();

        // Hız sınırı: yalnızca [EnableRateLimiting] taşıyan uç noktalar (giriş, kayıt, yenileme) sınırlanır.
        app.UseRateLimiter();

        app.MapControllers();

        // live: süreç ayakta mı (bağımlılıklara bakmaz). ready: SQL Server, Redis gibi bağımlılıklar hazır mı.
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

        // OpenAPI belgesi: /openapi/v1.json. Swagger arayüzü bu belgeyi okur: /swagger.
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
