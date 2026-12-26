using FluentValidation;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TripWise.Application;
using TripWise.Application.Common.DependencyInjection;
using TripWise.Application.Features.Stations;

namespace TripWise.UnitTests.Application;

public sealed class ServiceInstallerScanTests
{
    [Fact]
    public void Scanning_application_assembly_registers_feature_services_and_validators()
    {
        var services = new ServiceCollection();

        services.AddInstallersFromAssemblies(new ConfigurationBuilder().Build(), ApplicationAssembly.Instance);

        // We never called StationsInstaller by name anywhere; the scan found it.
        Assert.Contains(services, d => d.ServiceType == typeof(IStationService) && d.Lifetime == ServiceLifetime.Scoped);
        Assert.Contains(services, d => d.ServiceType == typeof(IValidator<StationListQuery>));
        Assert.Contains(services, d => d.ServiceType == typeof(TimeProvider));
    }

    [Fact]
    public void Scanning_same_assembly_twice_runs_installers_once()
    {
        var services = new ServiceCollection();

        services.AddInstallersFromAssemblies(new ConfigurationBuilder().Build(), ApplicationAssembly.Instance, ApplicationAssembly.Instance);

        Assert.Single(services, d => d.ServiceType == typeof(IStationService));
    }
}
