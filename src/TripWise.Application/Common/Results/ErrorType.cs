namespace TripWise.Application.Common.Results;

/// <summary>The kind of error; the API layer maps it to an HTTP status code.</summary>
public enum ErrorType
{
    /// <summary>Unexpected error → 500.</summary>
    Failure = 0,

    /// <summary>Input validation failed → 400.</summary>
    Validation = 1,

    /// <summary>Authentication failed → 401.</summary>
    Unauthorized = 2,

    /// <summary>Identity is known but not authorized → 403.</summary>
    Forbidden = 3,

    /// <summary>Record not found → 404.</summary>
    NotFound = 4,

    /// <summary>Conflict with the resource's current state (e.g. seat taken by someone else, concurrent update) → 409.</summary>
    Conflict = 5,

    /// <summary>The request is well-formed but violates a business rule → 422.</summary>
    BusinessRule = 6,

    /// <summary>A dependency (e.g. the model server) is not responding right now → 503.</summary>
    Unavailable = 7,

    /// <summary>Payment could not be taken (card declined) → 402.</summary>
    PaymentRequired = 8,
}
