using FluentValidation;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TripWise.Application.Common.DependencyInjection;

namespace TripWise.Application;

/// <summary>Shared, feature-independent registrations of the Application layer.</summary>
internal sealed class ApplicationInstaller : IServiceInstaller
{
    public void Install(IServiceCollection services, IConfiguration configuration)
    {
        // All FluentValidation validators (AbstractValidator<T>) in this assembly are registered automatically;
        // a new validator needs no separate registration.
        services.AddValidatorsFromAssembly(ApplicationAssembly.Instance, includeInternalTypes: true);

        // The clock is read through TimeProvider instead of DateTime.UtcNow directly; tests can supply a fake clock.
        services.TryAddSingleton(TimeProvider.System);
    }
}
