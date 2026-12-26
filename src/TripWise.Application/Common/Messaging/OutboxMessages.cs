using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using TripWise.Domain.Messaging;

namespace TripWise.Application.Common.Messaging;

/// <summary>Outbox satırı üretir ve gövdesini okur; yazan ve okuyan taraf aynı JSON ayarlarını kullanır.</summary>
public static class OutboxMessages
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>
    /// Yeni outbox satırı. Çağıran bunu iş verisiyle AYNI <c>SaveChanges</c> içinde kaydeder. O anki izin bağlamı
    /// (<c>Activity.Current</c>) satıra yazılır; işleyici kendi izini ona bağlar.
    /// </summary>
    public static OutboxMessage Create<TPayload>(string type, TPayload payload, DateTime occurredAt) => new()
    {
        Type = type,
        Payload = JsonSerializer.Serialize(payload, Json),
        OccurredAt = occurredAt,
        TraceParent = Activity.Current?.Id,
    };

    /// <summary>Gövdeyi okur; bozuksa <see cref="OutboxPermanentException"/> fırlatır (yeniden denemek düzeltmez).</summary>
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
