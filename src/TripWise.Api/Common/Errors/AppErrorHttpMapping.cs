using TripWise.Application.Common.Results;

namespace TripWise.Api.Common.Errors;

internal static class AppErrorHttpMapping
{
    /// <summary>Uygulama hata türünü HTTP durum koduna çevirir. Tek yerde durur; controller'lar kod seçmez.</summary>
    public static int ToStatusCode(this ErrorType type) => type switch
    {
        ErrorType.Validation => StatusCodes.Status400BadRequest,
        ErrorType.Unauthorized => StatusCodes.Status401Unauthorized,
        ErrorType.Forbidden => StatusCodes.Status403Forbidden,
        ErrorType.NotFound => StatusCodes.Status404NotFound,
        ErrorType.Conflict => StatusCodes.Status409Conflict,
        ErrorType.BusinessRule => StatusCodes.Status422UnprocessableEntity,
        ErrorType.Unavailable => StatusCodes.Status503ServiceUnavailable,
        ErrorType.PaymentRequired => StatusCodes.Status402PaymentRequired,
        _ => StatusCodes.Status500InternalServerError,
    };
}
