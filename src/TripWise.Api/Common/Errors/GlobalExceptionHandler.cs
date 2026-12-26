using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TripWise.Domain.Common;

namespace TripWise.Api.Common.Errors;

/// <summary>
/// Yakalanmamış exception'ları ProblemDetails yanıtına çevirir. Beklenen hatalar buraya düşmez (onlar Result ile
/// döner); burası son güvenlik ağıdır. İç ayrıntı (stack trace, SQL) istemciye sızdırılmaz, yalnızca günlüğe yazılır.
/// </summary>
internal sealed partial class GlobalExceptionHandler(
    IProblemDetailsService problemDetailsService,
    ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        // "switch ifadesi": exception'ın türüne göre (durum kodu, kod, mesaj) üçlüsü seçilir.
        var (status, code, detail) = exception switch
        {
            // Bir alan kuralı çiğnendi (ör. satılmış koltuğu tutmak): istemcinin düzeltebileceği bir durum.
            DomainException domain => (StatusCodes.Status422UnprocessableEntity, domain.Code, domain.Message),

            // RowVersion uyuşmadı: kayıt biz okuduktan sonra başkası tarafından değiştirildi.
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
