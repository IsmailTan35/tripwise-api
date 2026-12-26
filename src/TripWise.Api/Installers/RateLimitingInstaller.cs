using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Mvc;
using TripWise.Api.Common.Errors;
using TripWise.Api.Common.RateLimiting;
using TripWise.Application.Common.DependencyInjection;

namespace TripWise.Api.Installers;

/// <summary>
/// ASP.NET Core'un yerleşik hız sınırlayıcısı (Microsoft.AspNetCore.RateLimiting). Ara katman istek hattında
/// <c>UseRateLimiter()</c> ile etkinleşir; yalnızca <c>[EnableRateLimiting]</c> taşıyan uç noktaları sınırlar.
/// </summary>
internal sealed class RateLimitingInstaller : IServiceInstaller
{
    public const string RejectedCode = "rate_limit.exceeded";

    public void Install(IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<AuthRateLimitOptions>()
            .BindConfiguration(AuthRateLimitOptions.SectionName)
            .Validate(o => o.PermitLimit > 0 && o.WindowSeconds > 0, "RateLimiting:Auth değerleri sıfırdan büyük olmalıdır.")
            .ValidateOnStart();

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

            // Politika sınıfı DI kabından kurulur; ayarları kayıt anında değil çalışırken okur (options deseni).
            options.AddPolicy<string, AuthRateLimiterPolicy>(AuthRateLimiterPolicy.Name);

            options.OnRejected = async (context, cancellationToken) =>
            {
                var httpContext = context.HttpContext;

                // Retry-After: istemci kaç saniye sonra yeniden deneyebileceğini öğrenir.
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    httpContext.Response.Headers.RetryAfter =
                        ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
                }

                var problem = new ProblemDetails
                {
                    Status = StatusCodes.Status429TooManyRequests,
                    Title = "Too Many Requests",
                    Detail = "Çok fazla deneme yaptınız. Lütfen biraz bekleyip yeniden deneyin.",
                };
                problem.Extensions[ProblemDetailsExtensions.CodeKey] = RejectedCode;

                await httpContext.RequestServices.GetRequiredService<IProblemDetailsService>()
                    .TryWriteAsync(new ProblemDetailsContext { HttpContext = httpContext, ProblemDetails = problem });
            };
        });
    }
}
