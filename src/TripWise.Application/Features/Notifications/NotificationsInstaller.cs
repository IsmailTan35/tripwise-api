using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TripWise.Application.Common.DependencyInjection;
using TripWise.Application.Common.Messaging;

namespace TripWise.Application.Features.Notifications;

internal sealed class NotificationsInstaller : IServiceInstaller
{
    public void Install(IServiceCollection services, IConfiguration configuration)
    {
        // Aynı arayüze birden çok kayıt: outbox işi IEnumerable<IOutboxMessageHandler> alır ve türe göre seçer.
        // Yeni mesaj türü eklemek = yeni işleyici sınıfı + burada tek satır.
        services.AddScoped<IOutboxMessageHandler, TicketIssuedEmailHandler>();
        services.AddScoped<IOutboxMessageHandler, ReservationCancelledEmailHandler>();
    }
}
