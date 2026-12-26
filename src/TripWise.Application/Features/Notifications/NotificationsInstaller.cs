using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TripWise.Application.Common.DependencyInjection;
using TripWise.Application.Common.Messaging;

namespace TripWise.Application.Features.Notifications;

internal sealed class NotificationsInstaller : IServiceInstaller
{
    public void Install(IServiceCollection services, IConfiguration configuration)
    {
        // Multiple registrations for the same interface: the outbox job takes IEnumerable<IOutboxMessageHandler> and picks by type.
        // Adding a new message type = a new handler class + one line here.
        services.AddScoped<IOutboxMessageHandler, TicketIssuedEmailHandler>();
        services.AddScoped<IOutboxMessageHandler, ReservationCancelledEmailHandler>();
    }
}
