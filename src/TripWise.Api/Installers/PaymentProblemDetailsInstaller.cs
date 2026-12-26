using Microsoft.AspNetCore.Mvc;
using TripWise.Application.Common.DependencyInjection;

namespace TripWise.Api.Installers;

/// <summary>
/// ASP.NET'in hazır durum kodu → ProblemDetails başlığı tablosunda 402 yoktur; eklenmezse "kart reddedildi"
/// yanıtı <c>title</c> ve <c>type</c> alanları olmadan döner.
/// </summary>
internal sealed class PaymentProblemDetailsInstaller : IServiceInstaller
{
    public void Install(IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<ApiBehaviorOptions>(options =>
            options.ClientErrorMapping[StatusCodes.Status402PaymentRequired] = new ClientErrorData
            {
                Title = "Payment Required",
                Link = "https://tools.ietf.org/html/rfc9110#section-15.5.3",
            });
    }
}
