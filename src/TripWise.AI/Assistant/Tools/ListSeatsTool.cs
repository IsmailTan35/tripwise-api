using System.Text.Json.Nodes;
using TripWise.Application.Features.Trips;

namespace TripWise.AI.Assistant.Tools;

/// <summary>
/// <c>list_seats</c>: bir seferin şu an boş koltuklarını listeler (<c>GET /api/trips/{id}/seats</c> ile aynı
/// servis). Salt okunurdur; koltuk tutmaz.
/// </summary>
internal sealed class ListSeatsTool(ITripSeatService seats) : AssistantTool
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

        // Küçük modeller uzun kimliği kısaltabilir ya da uydurabilir; Guid değilse serviste hiç aranmaz.
        if (!Guid.TryParse(tripIdText, out var tripId))
        {
            return ToolOutput.Error($"trip_id geçerli bir sefer kimliği değil: '{tripIdText}'. Önce search_trips çağır ve sonucundaki trip_id değerini aynen kullan.");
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
