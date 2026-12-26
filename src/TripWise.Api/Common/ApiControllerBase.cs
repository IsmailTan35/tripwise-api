using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using TripWise.Api.Common.Errors;
using TripWise.Application.Common.Results;

namespace TripWise.Api.Common;

/// <summary>
/// Base of all controllers. A controller stays thin: it forwards the request to a service and converts the returned
/// <see cref="Result"/> into an HTTP response. Business rules and data access are not written in controllers.
/// </summary>
/// <remarks>
/// [ApiController] enables: an automatic 400 (ValidationProblemDetails) on body/query binding errors, and
/// inference of the parameter source (body, query, route).
/// </remarks>
[ApiController]
public abstract class ApiControllerBase : ControllerBase
{
    /// <summary>200 + value on success; on failure, a ProblemDetails matching the error type.</summary>
    protected ActionResult<T> FromResult<T>(Result<T> result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return result.IsSuccess ? Ok(result.Value) : ToProblem(result.Error);
    }

    /// <summary>For operations that carry no value: 204 on success, ProblemDetails on failure.</summary>
    protected ActionResult FromResult(Result result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return result.IsSuccess ? NoContent() : ToProblem(result.Error);
    }

    /// <summary>
    /// Converts an <see cref="AppError"/> into an RFC 9457 ProblemDetails response. Besides the standard fields
    /// (type, title, status, detail), the body contains <c>code</c> and <c>traceId</c>.
    /// </summary>
    protected ObjectResult ToProblem(AppError error)
    {
        ArgumentNullException.ThrowIfNull(error);

        var status = error.Type.ToStatusCode();
        ProblemDetails problem;

        if (error.ValidationErrors is not null)
        {
            var modelState = new ModelStateDictionary();

            foreach (var (field, messages) in error.ValidationErrors)
            {
                foreach (var message in messages)
                {
                    modelState.AddModelError(field, message);
                }
            }

            problem = ProblemDetailsFactory.CreateValidationProblemDetails(HttpContext, modelState, status, detail: error.Message);
        }
        else
        {
            problem = ProblemDetailsFactory.CreateProblemDetails(HttpContext, status, detail: error.Message);
        }

        problem.Extensions[ProblemDetailsExtensions.CodeKey] = error.Code;
        return new ObjectResult(problem) { StatusCode = status };
    }
}
