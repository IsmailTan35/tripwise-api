namespace TripWise.Domain.Common;

/// <summary>
/// Thrown when a domain rule is violated (e.g. trying to hold a sold seat).
/// <see cref="Code"/> is a stable machine-readable key; the API returns it inside ProblemDetails.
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
