using System.Diagnostics.CodeAnalysis;

namespace TripWise.Application.Common.Results;

/// <summary>
/// Bir işlemin sonucu: ya başarı ya da <see cref="AppError"/>. Beklenen başarısızlıklar (kayıt yok,
/// koltuk dolu...) exception ile değil bu tiple döner; exception yalnızca gerçekten beklenmeyen durumlar içindir.
/// TypeScript'teki <c>{ ok: true, value } | { ok: false, error }</c> birleşim tipinin karşılığıdır.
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

    // Örtük dönüşüm: Result dönen bir metotta doğrudan "return AppError.NotFound(...);" yazılabilir.
    public static implicit operator Result(AppError error) => Failure(error);
}

/// <summary>Başarı durumunda <typeparamref name="T"/> türünde değer taşıyan sonuç.</summary>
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

    /// <summary>Başarılı sonucun değeri. Başarısız sonuçta okunursa hata fırlatır.</summary>
    public T Value => IsSuccess
        ? _value!
        : throw new InvalidOperationException($"Başarısız sonucun değeri okunamaz: {Error.Code}");

    public TOut Match<TOut>(Func<T, TOut> onSuccess, Func<AppError, TOut> onFailure)
    {
        ArgumentNullException.ThrowIfNull(onSuccess);
        ArgumentNullException.ThrowIfNull(onFailure);
        return IsSuccess ? onSuccess(_value!) : onFailure(Error);
    }

    // Örtük dönüşümler: "return dto;" ve "return AppError.NotFound(...);" ikisi de Result<T> üretir.
    public static implicit operator Result<T>(T value) => new(value);

    public static implicit operator Result<T>(AppError error) => Failure<T>(error);
}
