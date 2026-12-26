using System.Globalization;
using System.Text.Json.Nodes;
using TripWise.Application.Common.Results;
using TripWise.Application.Common.Security;
using TripWise.Application.Features.Assistant;
using TripWise.Application.Features.Reservations;
using TripWise.Domain.Reservations;

namespace TripWise.AI.Assistant.Tools;

/// <summary>
/// <c>create_reservation_draft</c>: the assistant's only tool with write access. Creates a <b>draft</b> that holds
/// the seats for a short time (same service as <c>POST /api/reservations</c>, source <c>Assistant</c>). It does not confirm
/// and does not take payment: confirmation comes from the user via <c>POST /api/assistant/drafts/{id}/confirm</c>.
/// </summary>
/// <remarks>
/// Identity is not taken from the model: the draft is always opened on behalf of the session owner (<see cref="ICurrentUser"/>); the model
/// cannot point to another user through a parameter. At most one draft is created per user message: a model stuck in a loop
/// cannot hold seats one after another.
/// </remarks>
internal sealed class CreateReservationDraftTool(
    IReservationDraftService drafts,
    ICurrentUser currentUser,
    AssistantTurn turn) : AssistantTool
{
    public const string ToolName = "create_reservation_draft";

    public override string Name => ToolName;

    public override string Description =>
        "Kullanıcı açıkça koltuk ayırmanı istediğinde TASLAK rezervasyon oluşturur ve koltukları 10 dakika tutar. " +
        "Kesinleştirmez, ödeme almaz, bilet kesmez; onay ve ödemeyi kullanıcı kendisi yapar. " +
        "trip_id search_trips sonucundan, seat_numbers o sefer için list_seats sonucundaki boş koltuklardan seçilmelidir. " +
        "Kullanıcı yalnızca seferleri ya da koltukları görmek istiyorsa çağırma.";

    protected override string SchemaJson =>
        """
        {
          "type": "object",
          "properties": {
            "trip_id": { "type": "string", "description": "search_trips sonucundaki trip_id" },
            "seat_numbers": {
              "type": "array",
              "items": { "type": "integer" },
              "minItems": 1,
              "maxItems": 5,
              "description": "Ayrılacak koltuk numaraları (en fazla 5), list_seats sonucundaki boş koltuklardan. Birden çok koltuk tek çağrıda gönderilir."
            }
          },
          "required": ["trip_id", "seat_numbers"]
        }
        """;

    public override async Task<ToolOutput> ExecuteAsync(ToolArguments arguments, CancellationToken cancellationToken)
    {
        if (turn.Drafts.Count > 0)
        {
            return ToolOutput.Error(
                "Bu mesaj için zaten bir taslak oluşturuldu. Yeni taslak oluşturma; kullanıcıya var olan taslağı anlat.",
                "Mesaj başına tek taslak sınırı");
        }

        var tripIdText = arguments.GetString("trip_id");

        if (!Guid.TryParse(tripIdText, out var tripId))
        {
            return ToolOutput.Error($"trip_id geçerli bir sefer kimliği değil: '{tripIdText}'. Önce search_trips çağır ve sonucundaki trip_id değerini aynen kullan.");
        }

        var seatNumbers = arguments.GetIntegerList("seat_numbers");

        if (seatNumbers is null || seatNumbers.Count == 0)
        {
            return ToolOutput.Error("seat_numbers tam sayılardan oluşan bir dizi olmalı (ör. [14] ya da [14, 15]). Koltuk numaralarını list_seats sonucundan seç.");
        }

        var result = await drafts.CreateDraftAsync(
            new CreateReservationDraftCommand(currentUser.RequireUserId(), tripId, seatNumbers, ReservationSource.Assistant),
            cancellationToken);

        if (result.IsFailure)
        {
            return ToolOutput.Error(Explain(result.Error), $"Taslak oluşturulamadı: {result.Error.Message}");
        }

        var reservation = result.Value;

        // ExpiresAt is always set on a draft; if it comes back empty, "now" is not written so the card does not show a wrong time; the rule duration is added instead.
        var expiresAt = reservation.ExpiresAt ?? reservation.CreatedAt + ReservationRules.HoldDuration;

        turn.AddDraft(new AssistantDraftCardDto(
            reservation.Id,
            reservation.Pnr,
            reservation.Trip,
            [.. reservation.Items.OrderBy(i => i.SeatNumber).Select(i => new AssistantDraftSeatDto(i.SeatNumber, i.IsWindow, i.IsSingle, i.Price))],
            reservation.TotalAmount,
            reservation.Currency,
            expiresAt,
            $"/api/assistant/drafts/{reservation.Id}/confirm",
            $"/api/reservations/{reservation.Id}/payments"));

        var payload = new JsonObject
        {
            ["draft_id"] = reservation.Id.ToString(),
            ["status"] = ReservationToolFormat.StatusText(reservation.Status),
            ["trip"] = ReservationToolFormat.Trip(reservation.Trip),
            ["seats"] = ReservationToolFormat.Seats(reservation),
            ["total_try"] = reservation.TotalAmount,
            ["seats_held_until"] = ReservationToolFormat.Local(expiresAt),
            ["hold_minutes"] = (int)ReservationRules.HoldDuration.TotalMinutes,
            ["next_step"] = "Bu bir TASLAKTIR: rezervasyon kesinleşmedi, ödeme alınmadı, bilet kesilmedi. Kullanıcıya seferi, koltukları, " +
                "tutarı ve koltukların ne zamana kadar tutulduğunu söyle; onay kartından yolcu bilgilerini girip onaylaması ve " +
                "ödemeyi kendisinin yapması gerektiğini belirt.",
        };

        var seats = string.Join(", ", reservation.Items.Select(i => i.SeatNumber).Order().Select(n => n.ToString(CultureInfo.InvariantCulture)));

        return ToolOutput.Ok(
            payload,
            string.Create(CultureInfo.InvariantCulture, $"Taslak oluşturuldu: {ReservationToolFormat.Route(reservation.Trip)}, koltuk {seats}, {reservation.TotalAmount:0.##} TL"));
    }

    /// <summary>
    /// Returns the service error together with guidance the model can use to choose its next step. The common point: if the
    /// seat could not be taken the model does not hold another seat on its own initiative, it offers the user options.
    /// </summary>
    private static string Explain(AppError error) => error.Code switch
    {
        "trip.not_found" =>
            "Bu trip_id ile sefer bulunamadı. Önce search_trips çağır ve sonucundaki trip_id değerini aynen kullan.",
        "reservation.too_many_seats" =>
            $"{error.Message} Taslak oluşturulmadı. Kullanıcıya bunu söyle ve koltukları en fazla {ReservationRules.MaxSeatsPerReservation}'erli gruplara bölmek isteyip istemediğini sor.",
        "reservation.trip_not_on_sale" =>
            $"{error.Message} Taslak oluşturulmadı. Kullanıcıya bunu söyle; isterse search_trips ile başka sefer öner.",
        "reservation.seat_not_found" =>
            $"{error.Message} Taslak oluşturulmadı. list_seats ile bu seferin boş koltuklarını al ve kullanıcıya seçenek sun.",
        "reservation.seats_unavailable" or "reservation.seats_busy" =>
            $"{error.Message} Taslak oluşturulmadı. list_seats ile güncel boş koltukları al ve kullanıcıya seçenek sun; kullanıcı seçmeden başka koltuk ayırma.",
        "validation.failed" when error.ValidationErrors is { Count: > 0 } errors =>
            $"Geçersiz parametre: {string.Join(" ", errors.SelectMany(e => e.Value))} Taslak oluşturulmadı.",
        _ => $"{error.Message} Taslak oluşturulmadı.",
    };
}
