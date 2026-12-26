using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TripWise.Application.Common.DependencyInjection;
using TripWise.Application.Features.Notifications;

namespace TripWise.Infrastructure.Email;

internal sealed class EmailInstaller : IServiceInstaller
{
    public void Install(IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<SmtpOptions>().BindConfiguration(SmtpOptions.SectionName);

        // Durum tutmaz (her gönderimde yeni bağlantı), bu yüzden tek örnek yeterlidir.
        services.AddSingleton<IEmailSender, SmtpEmailSender>();
    }
}
