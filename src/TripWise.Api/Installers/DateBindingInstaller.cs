using Microsoft.AspNetCore.Mvc;
using TripWise.Api.Common.Binding;
using TripWise.Application.Common.DependencyInjection;

namespace TripWise.Api.Installers;

/// <summary>Enables the strict <c>yyyy-MM-dd</c> binder for date parameters on all endpoints.</summary>
internal sealed class DateBindingInstaller : IServiceInstaller
{
    public void Install(IServiceCollection services, IConfiguration configuration)
    {
        // Configure<MvcOptions>: adds to the options set up by AddControllers; independent of call order.
        // Insert(0): providers are asked in order and the first to say "I'll bind it" wins; it must come before the default.
        services.Configure<MvcOptions>(options => options.ModelBinderProviders.Insert(0, new IsoDateOnlyModelBinderProvider()));
    }
}
