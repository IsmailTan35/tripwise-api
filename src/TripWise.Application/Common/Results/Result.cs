using System.Diagnostics.CodeAnalysis;

namespace TripWise.Application.Common.Results;

/// <summary>
/// The outcome of an operation: either success or an <see cref="AppError"/>. Expected failures (record not found,
/// seat taken...) are returned with this type, not as exceptions; exceptions are only for truly unexpected situations.
/// It is the counterpart of TypeScript's <c>{ ok: true, value } | { ok: false, error }</c> union type.
/// </summary>
public class Result
{
    protected Result(AppError? error)
    {
        Error = error;
    }

    [MemberNotNullWhen(false, nameof(Error))]
    public bool IsSuccess => Error is null;

    [MemberNotNullWhen(true, nameof(Error))]
    public bool IsFailure => Error is not null;

    public AppError? Error { get; }

    public static Result Success() => new(null);

    public static Result Failure(AppError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return new Result(error);
    }

    public static Result<T> Success<T>(T value) => new(value);

    public static Result<T> Failure<T>(AppError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return new Result<T>(error);
    }

    // Implicit conversion: a method returning Result can write "return AppError.NotFound(...);" directly.
    public static implicit operator Result(AppError error) => Failure(error);
}

/// <summary>A result that carries a value of type <typeparamref name="T"/> on success.</summary>
public sealed class Result<T> : Result
{
    private readonly T? _value;

    internal Result(T value)
        : base(null)
    {
        _value = value;
    }

    internal Result(AppError error)
        : base(error)
    {
    }

    /// <summary>The value of a successful result. Throws if read on a failed result.</summary>
    public T Value => IsSuccess
        ? _value!
        : throw new InvalidOperationException($"Başarısız sonucun değeri okunamaz: {Error.Code}");

    public TOut Match<TOut>(Func<T, TOut> onSuccess, Func<AppError, TOut> onFailure)
    {
        ArgumentNullException.ThrowIfNull(onSuccess);
        ArgumentNullException.ThrowIfNull(onFailure);
        return IsSuccess ? onSuccess(_value!) : onFailure(Error);
    }

    // Implicit conversions: "return dto;" and "return AppError.NotFound(...);" both produce a Result<T>.
    public static implicit operator Result<T>(T value) => new(value);

    public static implicit operator Result<T>(AppError error) => Failure<T>(error);
}
