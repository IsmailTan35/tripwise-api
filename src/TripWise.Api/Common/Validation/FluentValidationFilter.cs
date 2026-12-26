using FluentValidation;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Options;

namespace TripWise.Api.Common.Validation;

/// <summary>
/// Her action çalışmadan önce parametrelerini doğrular: parametrenin türü için kayıtlı bir
/// <c>IValidator&lt;T&gt;</c> varsa çalıştırılır; hata varsa action hiç çağrılmaz ve 400
/// (ValidationProblemDetails) döner. Böylece controller ve servislerde "validator.Validate" çağrısı yazılmaz;
/// bir istek sınıfına doğrulayıcı yazmak yeterlidir.
/// </summary>
internal sealed class FluentValidationFilter(IOptions<ApiBehaviorOptions> apiBehavior) : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        foreach (var argument in context.ActionArguments.Values)
        {
            if (argument is null)
            {
                continue;
            }

            // Çalışma zamanında IValidator<ArgümanTürü> kapalı tipini kurup DI kabından ister; kayıtlı değilse null gelir.
            var validatorType = typeof(IValidator<>).MakeGenericType(argument.GetType());

            if (context.HttpContext.RequestServices.GetService(validatorType) is not IValidator validator)
            {
                continue;
            }

            var result = await validator.ValidateAsync(new ValidationContext<object>(argument), context.HttpContext.RequestAborted);

            foreach (var failure in result.Errors)
            {
                context.ModelState.AddModelError(failure.PropertyName, failure.ErrorMessage);
            }
        }

        if (!context.ModelState.IsValid)
        {
            // Model bağlama hatalarıyla aynı yanıt biçimi kullanılır (bkz. ValidationProblemResponse).
            context.Result = apiBehavior.Value.InvalidModelStateResponseFactory(context);
            return;
        }

        await next();
    }
}
