using System.Globalization;
using System.Text.Json.Nodes;
using TripWise.Application.Common.Security;
using TripWise.Application.Features.Reservations;
using TripWise.Domain.Reservations;

namespace TripWise.AI.Assistant.Tools;

/// <summary>
/// <c>get_my_reservations</c>: oturum sahibinin son rezervasyonlarını listeler
/// (<c>GET /api/reservations/mine</c> ile aynı servis). Parametre almaz: "kimin rezervasyonu" sorusunun cevabı
/// modelden değil oturumdan gelir, bu yüzden model başka birinin kaydını isteyemez.
/// </summary>
internal sealed class GetMyReservationsTool(
    IReservationQueryService reservations,
    ICurrentUser currentUser,
    AssistantTurn turn,
    TimeProvider timeProvider) : AssistantTool
{
    public const string ToolName = "get_my_reservations";

    /// <summary>Modele verilen en çok kayıt; bağlamı doldurmamak için son kayıtlarla sınırlıdır.</summary>
    private const int MaxReservations = 10;

    public override string Name => ToolName;

    public override string Description =>
        "Giriş yapmış kullanıcının kendi rezervasyonlarını (taslak, ödeme bekleyen, kesinleşmiş, iptal, süresi dolmuş) " +
        "yeniden eskiye listeler. Parametre almaz. Başka birinin rezervasyonunu ya da PNR'ını sorgulayamaz.";

    protected override string SchemaJson => """{ "type": "object", "properties": {} }""";

    public override async Task<ToolOutput> ExecuteAsync(ToolArguments arguments, CancellationToken cancellationToken)
    {
        var page = await reservations.ListForUserAsync(
            currentUser.RequireUserId(),
            new ReservationListQuery { PageSize = MaxReservations },
            cancellationToken);

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var items = new JsonArray();

        foreach (var reservation in page.Items)
        {
            var item = new JsonObject
            {
                ["pnr"] = reservation.Pnr,
                ["status"] = ReservationToolFormat.StatusText(reservation.Status),
                ["created_by"] = reservation.Source == ReservationSource.Assistant ? "asistan" : "kullanıcı",
                ["trip"] = ReservationToolFormat.Trip(reservation.Trip),
                ["seat_numbers"] = new JsonArray([.. reservation.Items.Select(i => i.SeatNumber).Order().Select(n => (JsonNode)n)]),
                ["total_try"] = reservation.TotalAmount,
            };

            // Tutma süresi yalnızca taslak ve ödeme bekleyen kayıtta anlamlıdır.
            if (reservation is { Status: ReservationStatus.Draft or ReservationStatus.PendingPayment, ExpiresAt: { } expiresAt })
            {
                item["seats_held_until"] = ReservationToolFormat.Local(expiresAt);
                item["minutes_left"] = Math.Max(0, (int)Math.Floor((expiresAt - now).TotalMinutes));
            }

            if (reservation.Status == ReservationStatus.Confirmed)
            {
                turn.SawConfirmedReservation = true;
            }

            items.Add(item);
        }

        var payload = new JsonObject
        {
            ["total_count"] = page.TotalCount,
            ["reservations"] = items,
        };

        if (page.TotalCount == 0)
        {
            payload["message"] = "Kullanıcının hiç rezervasyonu yok. Kayıt uydurma.";
        }
        else if (page.TotalCount > page.Items.Count)
        {
            payload["message"] = string.Create(CultureInfo.InvariantCulture, $"Yalnızca son {page.Items.Count} kayıt listelendi.");
        }

        return ToolOutput.Ok(payload, string.Create(CultureInfo.InvariantCulture, $"{page.TotalCount} rezervasyon bulundu"));
    }
}
