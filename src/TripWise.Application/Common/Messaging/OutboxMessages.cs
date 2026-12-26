using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using TripWise.Domain.Messaging;

namespace TripWise.Application.Common.Messaging;

/// <summary>Creates outbox rows and reads their payload; the writing and reading sides use the same JSON settings.</summary>
public static class OutboxMessages
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>
    /// A new outbox row. The caller saves it in the SAME <c>SaveChanges</c> as the business data. The current trace
    /// context (<c>Activity.Current</c>) is written to the row; the handler links its own trace to it.
    /// </summary>
    public static OutboxMessage Create<TPayload>(string type, TPayload payload, DateTime occurredAt) => new()
    {
        Type = type,
        Payload = JsonSerializer.Serialize(payload, Json),
        OccurredAt = occurredAt,
        TraceParent = Activity.Current?.Id,
    };

    /// <summary>Reads the payload; throws <see cref="OutboxPermanentException"/> if it is malformed (retrying will not fix it).</summary>
    public static TPayload ReadPayload<TPayload>(OutboxEnvelope message)
        where TPayload : class
    {
        ArgumentNullException.ThrowIfNull(message);

        try
        {
            return JsonSerializer.Deserialize<TPayload>(message.Payload, Json)
                ?? throw new OutboxPermanentException($"Outbox gövdesi boş. Tür: {message.Type}");
        }
        catch (JsonException exception)
        {
            throw new OutboxPermanentException($"Outbox gövdesi okunamadı. Tür: {message.Type}", exception);
        }
    }
}
