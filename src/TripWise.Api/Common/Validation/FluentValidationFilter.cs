using FluentValidation;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Options;

namespace TripWise.Api.Common.Validation;

/// <summary>
/// Validates each action's parameters before it runs: if an <c>IValidator&lt;T&gt;</c> is registered for the
/// parameter's type it is executed; if there are errors the action is never called and 400
/// (ValidationProblemDetails) is returned. This way no "validator.Validate" call is written in controllers or
/// services; writing a validator for a request class is enough.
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

            // Builds the closed type IValidator<ArgumentType> at runtime and requests it from the DI container; null if not registered.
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
            // The same response format as for model binding errors is used (see ValidationProblemResponse).
            context.Result = apiBehavior.Value.InvalidModelStateResponseFactory(context);
            return;
        }

        await next();
    }
}
