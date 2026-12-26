namespace TripWise.Application.Common.Results;

/// <summary>
/// Beklenen bir başarısızlığın tanımı. <see cref="Code"/> makinece okunur sabit anahtardır
/// (ör. "station.not_found"); <see cref="Message"/> kullanıcıya gösterilebilecek Türkçe açıklamadır.
/// </summary>
/// <remarks>
/// "record": değer eşitliği olan, değiştirilemez veri tipi. İki Error aynı alanlara sahipse eşittir.
/// </remarks>
public sealed record AppError(
    string Code,
    string Message,
    ErrorType Type,
    IReadOnlyDictionary<string, string[]>? ValidationErrors = null)
{
    public static AppError Failure(string code, string message) => new(code, message, ErrorType.Failure);

    public static AppError NotFound(string code, string message) => new(code, message, ErrorType.NotFound);

    public static AppError Conflict(string code, string message) => new(code, message, ErrorType.Conflict);

    public static AppError Unauthorized(string code, string message) => new(code, message, ErrorType.Unauthorized);

    public static AppError Forbidden(string code, string message) => new(code, message, ErrorType.Forbidden);

    public static AppError BusinessRule(string code, string message) => new(code, message, ErrorType.BusinessRule);

    public static AppError Unavailable(string code, string message) => new(code, message, ErrorType.Unavailable);

    public static AppError PaymentRequired(string code, string message) => new(code, message, ErrorType.PaymentRequired);

    public static AppError Validation(string code, string message) => new(code, message, ErrorType.Validation);

    /// <summary>Alan bazında doğrulama hataları: anahtar alan adı, değer o alanın mesajları.</summary>
    public static AppError Validation(IReadOnlyDictionary<string, string[]> errors) =>
        new("validation.failed", "Bir ya da daha fazla alan geçersiz.", ErrorType.Validation, errors);
}
