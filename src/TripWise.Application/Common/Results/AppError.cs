namespace TripWise.Application.Common.Results;

/// <summary>
/// Describes an expected failure. <see cref="Code"/> is the stable machine-readable key
/// (e.g. "station.not_found"); <see cref="Message"/> is the Turkish description that can be shown to the user.
/// </summary>
/// <remarks>
/// "record": an immutable data type with value equality. Two Errors are equal if they have the same fields.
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

    /// <summary>Per-field validation errors: the key is the field name, the value is that field's messages.</summary>
    public static AppError Validation(IReadOnlyDictionary<string, string[]> errors) =>
        new("validation.failed", "Bir ya da daha fazla alan geçersiz.", ErrorType.Validation, errors);
}
