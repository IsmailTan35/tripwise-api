using System.Text.Json.Nodes;
using TripWise.Application.Features.Trips;

namespace TripWise.AI.Assistant.Tools;

/// <summary>
/// <c>list_seats</c>: lists the currently free seats of a trip (same service as
/// <c>GET /api/trips/{id}/seats</c>). Read-only; it does not hold seats.
/// </summary>
internal sealed class ListSeatsTool(ITripSeatService seats, AssistantTurn turn) : AssistantTool
{
    public const string ToolName = "list_seats";

    public override string Name => ToolName;

    public override string Description =>
        "Bir seferin şu an boş olan koltuklarını numara, cam kenarı ve tekli bilgisi ve fiyatla listeler. " +
        "trip_id, search_trips sonucundaki bir sefer kimliği olmalıdır.";

    protected override string SchemaJson =>
        """
        {
          "type": "object",
          "properties": {
            "trip_id": { "type": "string", "description": "search_trips sonucundaki trip_id" },
            "window_only": { "type": "boolean", "description": "İsteğe bağlı. true ise yalnızca cam kenarı koltuklar. Kullanıcı istemediyse gönderme." },
            "single_only": { "type": "boolean", "description": "İsteğe bağlı. true ise yalnızca tekli koltuklar (2+1 düzenli otobüste). Kullanıcı istemediyse gönderme." }
          },
          "required": ["trip_id"]
        }
        """;

    public override async Task<ToolOutput> ExecuteAsync(ToolArguments arguments, CancellationToken cancellationToken)
    {
        var tripIdText = arguments.GetString("trip_id");

        // Small models may shorten or make up the long id; if it is not a Guid the service is not queried at all.
        if (!Guid.TryParse(tripIdText, out var tripId))
        {
            return ToolOutput.Error($"trip_id geçerli bir sefer kimliği değil: '{tripIdText}'. Önce search_trips çağır ve sonucundaki trip_id değerini aynen kullan.");
        }

        // For a booking request one trip is enough. In the evaluation the model listed the seats of all three trips (about 140
        // seats), filled the context and produced no answer at all. The rule in the prompt was not enough; the limit lives here, in code.
        if (turn.Routing?.BookingIntent == true && turn.SeatsListedForTrip is { } listed && listed != tripId)
        {
            return ToolOutput.Error(
                $"Koltuk ayırmak için tek sefer yeter: {listed} seferinin boş koltukları zaten listelendi. O listeden koltuk seçip create_reservation_draft çağır; başka seferi ancak kullanıcı isterse listele.",
                "Ayırma isteğinde tek sefer sınırı");
        }

        var filter = new TripSeatFilter
        {
            WindowOnly = arguments.GetBoolean("window_only"),
            SingleOnly = arguments.GetBoolean("single_only"),
            AvailableOnly = true,
        };

        var result = await seats.ListAsync(tripId, filter, cancellationToken);

        if (result.IsFailure)
        {
            return ToolOutput.Error("Bu trip_id ile sefer bulunamadı. Önce search_trips çağır ve sonucundaki trip_id değerini aynen kullan.", "Sefer bulunamadı");
        }

        if (result.Value.Count > 0)
        {
            turn.SeatsListedForTrip ??= tripId;
        }

        var items = new JsonArray();

        foreach (var seat in result.Value)
        {
            items.Add(new JsonObject
            {
                ["seat_number"] = seat.Number,
                ["is_window"] = seat.IsWindow,
                ["is_single"] = seat.IsSingle,
                ["price_try"] = seat.Price,
            });
        }

        var payload = new JsonObject
        {
            ["trip_id"] = tripId.ToString(),
            ["window_only"] = filter.WindowOnly,
            ["single_only"] = filter.SingleOnly,
            ["available_count"] = result.Value.Count,
            ["seats"] = items,
        };

        if (result.Value.Count == 0)
        {
            payload["message"] = "Bu ölçütlere uyan boş koltuk yok. Koltuk numarası uydurma.";
        }

        var kind = (filter.WindowOnly, filter.SingleOnly) switch
        {
            (true, true) => "cam kenarı tekli ",
            (true, false) => "cam kenarı ",
            (false, true) => "tekli ",
            _ => string.Empty,
        };

        return ToolOutput.Ok(payload, $"{result.Value.Count} boş {kind}koltuk");
    }
}
