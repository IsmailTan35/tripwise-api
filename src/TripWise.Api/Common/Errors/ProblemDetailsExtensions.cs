namespace TripWise.Api.Common.Errors;

internal static class ProblemDetailsExtensions
{
    /// <summary>Name of the machine-readable error code field in the ProblemDetails body (e.g. "station.not_found").</summary>
    public const string CodeKey = "code";
}
