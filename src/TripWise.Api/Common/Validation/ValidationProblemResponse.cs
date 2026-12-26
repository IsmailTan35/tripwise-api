using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using TripWise.Api.Common.Errors;

namespace TripWise.Api.Common.Validation;

/// <summary>
/// Geçersiz istekler için tek yanıt biçimi: 400 ValidationProblemDetails. Hem model bağlama hataları
/// (ör. <c>page=abc</c>) hem FluentValidation hataları buradan geçer; alan adları JSON'daki gibi camelCase döner.
/// </summary>
internal static class ValidationProblemResponse
{
    public const string Code = "validation.failed";

    public static IActionResult Create(ActionContext context)
    {
        var factory = context.HttpContext.RequestServices.GetRequiredService<ProblemDetailsFactory>();

        var problem = factory.CreateValidationProblemDetails(
            context.HttpContext,
            context.ModelState,
            StatusCodes.Status400BadRequest,
            detail: "Bir ya da daha fazla alan geçersiz.");

        problem.Errors = problem.Errors.ToDictionary(error => ToCamelCasePath(error.Key), error => error.Value);
        problem.Extensions[ProblemDetailsExtensions.CodeKey] = Code;

        return new BadRequestObjectResult(problem) { ContentTypes = { "application/problem+json" } };
    }

    /// <summary>"Passengers[0].FirstName" → "passengers[0].firstName".</summary>
    internal static string ToCamelCasePath(string path) =>
        string.Join('.', path.Split('.').Select(JsonNamingPolicy.CamelCase.ConvertName));
}
