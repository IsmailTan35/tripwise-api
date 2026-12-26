using System.Reflection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace TripWise.Application.Common.DependencyInjection;

public static class ServiceInstallerExtensions
{
    /// <summary>
    /// Verilen derlemelerdeki tüm <see cref="IServiceInstaller"/> sınıflarını bulur ve çalıştırır.
    /// Sıra, tam tip adına göre sabittir; böylece açılış her makinede aynı davranır.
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
            // Activator.CreateInstance: tipi çalışma zamanında, adını derleme anında bilmeden örnekler (reflection).
            var installer = (IServiceInstaller)Activator.CreateInstance(type)!;
            installer.Install(services, configuration);
        }

        return services;
    }
}
