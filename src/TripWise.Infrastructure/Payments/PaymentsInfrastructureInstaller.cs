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

        // Tek örnek: sahte servisin "yapılmış tahsilatlar" belleği istekler arasında yaşamalıdır.
        // Gerçek bir sağlayıcı adaptörü eklenirse yalnızca bu satır değişir.
        services.AddSingleton<FakePaymentGateway>();
        services.AddSingleton<IPaymentGateway>(provider => provider.GetRequiredService<FakePaymentGateway>());
    }
}
