using TripWise.Domain.Common;

namespace TripWise.Domain.Payments;

/// <summary>
/// Record of a request that came with an Idempotency-Key header. (UserId, Key) is unique: if the same key arrives a second
/// time the operation is not repeated, the stored response is returned. If the request hash differs, the key was misused.
/// </summary>
public sealed class IdempotencyRecord : Entity
{
    public required Guid UserId { get; set; }

    public required string Key { get; set; }

    /// <summary>SHA-256 hash of the request body (hex).</summary>
    public required string RequestHash { get; set; }

    public required string RequestPath { get; set; }

    /// <summary>Empty until the operation finishes; a second request arriving while it is empty means "operation in progress".</summary>
    public int? ResponseStatusCode { get; set; }

    public string? ResponseBody { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime? CompletedAt { get; set; }
}
