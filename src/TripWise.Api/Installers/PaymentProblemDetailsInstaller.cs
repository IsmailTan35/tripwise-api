using Microsoft.AspNetCore.Mvc;
using TripWise.Application.Common.DependencyInjection;

namespace TripWise.Api.Installers;

/// <summary>
/// ASP.NET's built-in status code → ProblemDetails title table has no 402; unless it is added, the "card declined"
/// response is returned without the <c>title</c> and <c>type</c> fields.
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
