using System.Reflection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace TripWise.Application.Common.DependencyInjection;

public static class ServiceInstallerExtensions
{
    /// <summary>
    /// Finds and runs all <see cref="IServiceInstaller"/> classes in the given assemblies.
    /// The order is fixed by full type name, so startup behaves the same on every machine.
    /// </summary>
    public static IServiceCollection AddInstallersFromAssemblies(
        this IServiceCollection services,
        IConfiguration configuration,
        params Assembly[] assemblies)
    {
        ArgumentNullException.ThrowIfNull(assemblies);

        var installerTypes = assemblies
            .Distinct()
            .SelectMany(assembly => assembly.DefinedTypes)
            .Where(type => type is { IsAbstract: false, IsInterface: false } && typeof(IServiceInstaller).IsAssignableFrom(type))
            .OrderBy(type => type.FullName, StringComparer.Ordinal);

        foreach (var type in installerTypes)
        {
            // Activator.CreateInstance: instantiates the type at runtime without knowing its name at compile time (reflection).
            var installer = (IServiceInstaller)Activator.CreateInstance(type)!;
            installer.Install(services, configuration);
        }

        return services;
    }
}
