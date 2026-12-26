using Microsoft.AspNetCore.Mvc;
using TripWise.Api.Common.Binding;
using TripWise.Application.Common.DependencyInjection;

namespace TripWise.Api.Installers;

/// <summary>Tüm uç noktalarda tarih parametreleri için katı <c>yyyy-MM-dd</c> bağlayıcısını devreye alır.</summary>
internal sealed class DateBindingInstaller : IServiceInstaller
{
    public void Install(IServiceCollection services, IConfiguration configuration)
    {
        // Configure<MvcOptions>: AddControllers'ın kurduğu seçeneklere ekleme yapar; çağrı sırasından bağımsızdır.
        // Insert(0): sağlayıcılar sırayla sorulur, ilk "ben bağlarım" diyen kazanır; varsayılandan önce gelmeli.
        services.Configure<MvcOptions>(options => options.ModelBinderProviders.Insert(0, new IsoDateOnlyModelBinderProvider()));
    }
}
