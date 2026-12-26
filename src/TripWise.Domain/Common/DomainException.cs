namespace TripWise.Domain.Common;

/// <summary>
/// Bir alan kuralı çiğnendiğinde fırlatılır (ör. satılmış koltuğu tutmaya çalışmak).
/// <see cref="Code"/> makinece okunur sabit bir anahtardır; API bunu ProblemDetails içinde döner.
/// </summary>
public sealed class DomainException : Exception
{
    public DomainException(string code, string message)
        : base(message)
    {
        Code = code;
    }

    public string Code { get; }
}
