using FluentValidation;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TripWise.Application.Common.DependencyInjection;

namespace TripWise.Application;

/// <summary>Application katmanının özelliklerden bağımsız ortak kayıtları.</summary>
internal sealed class ApplicationInstaller : IServiceInstaller
{
    public void Install(IServiceCollection services, IConfiguration configuration)
    {
        // Bu derlemedeki tüm FluentValidation doğrulayıcıları (AbstractValidator<T>) kendiliğinden kaydolur;
        // yeni doğrulayıcı yazınca ayrıca kayıt gerekmez.
        services.AddValidatorsFromAssembly(ApplicationAssembly.Instance, includeInternalTypes: true);

        // Saat, doğrudan DateTime.UtcNow yerine TimeProvider üzerinden okunur; testte sahte saat verilebilir.
        services.TryAddSingleton(TimeProvider.System);
    }
}
