using Microsoft.AspNetCore.Mvc.ModelBinding;
using TripWise.Application.Features.Trips;

namespace TripWise.Api.Common.Binding;

/// <summary>
/// Sorgu dizesindeki ve yoldaki <see cref="DateOnly"/> değerlerini yalnızca <c>yyyy-MM-dd</c> biçiminde kabul eder.
/// ASP.NET Core'un varsayılan bağlayıcısı <c>01.01.2027</c> ya da <c>1/2/2027</c> gibi biçimleri de ayrıştırır;
/// hangi sayının gün olduğu belirsiz olduğu için bunlar burada 400 ile reddedilir.
/// </summary>
/// <remarks>"Model binder": istekteki metni action parametresinin tipine çeviren bileşen.</remarks>
internal sealed class IsoDateOnlyModelBinder : IModelBinder
{
    public Task BindModelAsync(ModelBindingContext bindingContext)
    {
        ArgumentNullException.ThrowIfNull(bindingContext);

        var value = bindingContext.ValueProvider.GetValue(bindingContext.ModelName);

        // Parametre hiç gönderilmediyse ya da boşsa değer atanmaz: DateOnly? null kalır ve "zorunlu" kuralını
        // FluentValidation doğrulayıcısı uygular.
        if (value == ValueProviderResult.None || string.IsNullOrEmpty(value.FirstValue))
        {
            return Task.CompletedTask;
        }

        bindingContext.ModelState.SetModelValue(bindingContext.ModelName, value);

        if (value.Length == 1 && IsoDate.TryParse(value.FirstValue, out var date))
        {
            bindingContext.Result = ModelBindingResult.Success(date);
        }
        else
        {
            // ModelState hatası [ApiController] sayesinde action çalışmadan 400 validation.failed olarak döner.
            bindingContext.ModelState.TryAddModelError(bindingContext.ModelName, IsoDate.ErrorMessage);
            bindingContext.Result = ModelBindingResult.Failed();
        }

        return Task.CompletedTask;
    }
}

/// <summary>MVC'ye "DateOnly ve DateOnly? için bu bağlayıcıyı kullan" der.</summary>
internal sealed class IsoDateOnlyModelBinderProvider : IModelBinderProvider
{
    private static readonly IsoDateOnlyModelBinder Binder = new();

    public IModelBinder? GetBinder(ModelBinderProviderContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        // UnderlyingOrModelType: DateOnly? için DateOnly döner.
        return context.Metadata.UnderlyingOrModelType == typeof(DateOnly) && !context.Metadata.IsComplexType
            ? Binder
            : null;
    }
}
