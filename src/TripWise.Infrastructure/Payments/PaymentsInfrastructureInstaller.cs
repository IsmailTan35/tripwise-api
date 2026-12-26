using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TripWise.Application.Common.DependencyInjection;
using TripWise.Application.Features.Payments;

namespace TripWise.Infrastructure.Payments;

internal sealed class PaymentsInfrastructureInstaller : IServiceInstaller
{
    public void Install(IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<PaymentOptions>().BindConfiguration(PaymentOptions.SectionName);
        services.AddOptions<FakePaymentOptions>().BindConfiguration(FakePaymentOptions.SectionName);

        // Singleton: the fake service's memory of "completed charges" must survive across requests.
        // If a real provider adapter is added, only this line changes.
        services.AddSingleton<FakePaymentGateway>();
        services.AddSingleton<IPaymentGateway>(provider => provider.GetRequiredService<FakePaymentGateway>());
    }
}
