using Microsoft.AspNetCore.Mvc.ModelBinding;
using TripWise.Application.Features.Trips;

namespace TripWise.Api.Common.Binding;

/// <summary>
/// Accepts <see cref="DateOnly"/> values in the query string and the route only in <c>yyyy-MM-dd</c> format.
/// ASP.NET Core's default binder also parses formats such as <c>01.01.2027</c> or <c>1/2/2027</c>;
/// because it is ambiguous which number is the day, those are rejected here with 400.
/// </summary>
/// <remarks>"Model binder": the component that converts request text into the type of the action parameter.</remarks>
internal sealed class IsoDateOnlyModelBinder : IModelBinder
{
    public Task BindModelAsync(ModelBindingContext bindingContext)
    {
        ArgumentNullException.ThrowIfNull(bindingContext);

        var value = bindingContext.ValueProvider.GetValue(bindingContext.ModelName);

        // If the parameter was not sent at all or is empty, no value is assigned: DateOnly? stays null and the
        // "required" rule is enforced by the FluentValidation validator.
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
            // Thanks to [ApiController], the ModelState error is returned as 400 validation.failed before the action runs.
            bindingContext.ModelState.TryAddModelError(bindingContext.ModelName, IsoDate.ErrorMessage);
            bindingContext.Result = ModelBindingResult.Failed();
        }

        return Task.CompletedTask;
    }
}

/// <summary>Tells MVC "use this binder for DateOnly and DateOnly?".</summary>
internal sealed class IsoDateOnlyModelBinderProvider : IModelBinderProvider
{
    private static readonly IsoDateOnlyModelBinder Binder = new();

    public IModelBinder? GetBinder(ModelBinderProviderContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        // UnderlyingOrModelType: returns DateOnly for DateOnly?.
        return context.Metadata.UnderlyingOrModelType == typeof(DateOnly) && !context.Metadata.IsComplexType
            ? Binder
            : null;
    }
}
