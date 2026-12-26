using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TripWise.Domain.Common;

namespace TripWise.Api.Common.Errors;

/// <summary>
/// Converts unhandled exceptions into a ProblemDetails response. Expected errors do not end up here (they are returned
/// via Result); this is the last safety net. Internal detail (stack trace, SQL) is not leaked to the client, only logged.
/// </summary>
internal sealed partial class GlobalExceptionHandler(
    IProblemDetailsService problemDetailsService,
    ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        // "switch expression": the (status code, code, message) triple is chosen by the exception's type.
        var (status, code, detail) = exception switch
        {
            // A domain rule was violated (e.g. holding a sold seat): something the client can fix.
            DomainException domain => (StatusCodes.Status422UnprocessableEntity, domain.Code, domain.Message),

            // RowVersion mismatch: the record was changed by someone else after we read it.
            DbUpdateConcurrencyException => (
                StatusCodes.Status409Conflict,
                "concurrency.conflict",
                "Kayıt bu sırada başka bir işlem tarafından değiştirildi. Lütfen yeniden deneyin."),

            _ => (StatusCodes.Status500InternalServerError, "server.unexpected", "Beklenmeyen bir hata oluştu."),
        };

        if (status >= StatusCodes.Status500InternalServerError)
        {
            LogUnhandled(logger, exception, httpContext.Request.Method, httpContext.Request.Path);
        }
        else
        {
            LogHandled(logger, code, exception.Message);
        }

        httpContext.Response.StatusCode = status;

        var problem = new ProblemDetails { Status = status, Detail = detail };
        problem.Extensions[ProblemDetailsExtensions.CodeKey] = code;

        return await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = problem,
            Exception = exception,
        });
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Yakalanmamış hata: {Method} {Path}")]
    private static partial void LogUnhandled(ILogger logger, Exception exception, string method, string path);

    [LoggerMessage(Level = LogLevel.Information, Message = "İstek reddedildi: {Code} ({Reason})")]
    private static partial void LogHandled(ILogger logger, string code, string reason);
}
