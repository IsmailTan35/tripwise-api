using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace TripWise.Application.Common.DependencyInjection;

/// <summary>
/// A class that performs a feature's service registrations. At startup all TripWise assemblies are scanned and
/// every class implementing this interface is run; adding a feature does not require touching <c>Program.cs</c>.
/// </summary>
/// <remarks>
/// Rules: the class must have a parameterless constructor; installers must not rely on each other's order;
/// configuration values should, where possible, be read when the service is resolved rather than at registration
/// (options pattern), so tests can change the values afterwards.
/// </remarks>
public interface IServiceInstaller
{
    void Install(IServiceCollection services, IConfiguration configuration);
}
