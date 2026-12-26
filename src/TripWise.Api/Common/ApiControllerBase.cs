using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using TripWise.Api.Common.Errors;
using TripWise.Application.Common.Results;

namespace TripWise.Api.Common;

/// <summary>
/// Tüm controller'ların tabanı. Controller ince kalır: isteği servise iletir, dönen <see cref="Result"/> değerini
/// HTTP yanıtına çevirir. İş kuralı ve veri erişimi controller'da yazılmaz.
/// </summary>
/// <remarks>
/// [ApiController] şunları açar: gövde/sorgu bağlama hatalarında kendiliğinden 400 (ValidationProblemDetails),
/// parametre kaynağının (gövde, sorgu, yol) çıkarımı.
/// </remarks>
[ApiController]
public abstract class ApiControllerBase : ControllerBase
{
    /// <summary>Başarıda 200 + değer, başarısızlıkta hata türüne uygun ProblemDetails.</summary>
    protected ActionResult<T> FromResult<T>(Result<T> result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return result.IsSuccess ? Ok(result.Value) : ToProblem(result.Error);
    }

    /// <summary>Değer taşımayan işlemler için: başarıda 204, başarısızlıkta ProblemDetails.</summary>
    protected ActionResult FromResult(Result result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return result.IsSuccess ? NoContent() : ToProblem(result.Error);
    }

    /// <summary>
    /// <see cref="AppError"/> değerini RFC 9457 ProblemDetails yanıtına çevirir. Gövdede standart alanların
    /// (type, title, status, detail) yanında <c>code</c> ve <c>traceId</c> bulunur.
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
