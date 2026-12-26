using System.Globalization;
using System.Text.Json.Nodes;
using TripWise.Application.Common.Time;
using TripWise.Application.Features.Reservations;
using TripWise.Domain.Reservations;

namespace TripWise.AI.Assistant.Tools;

/// <summary>Common fields the reservation tools give the model. Times are written in Turkey time; the model does no time zone conversion.</summary>
internal static class ReservationToolFormat
{
    public static string Local(DateTime utc) => TurkeyTime.ToLocal(utc).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    public static string Route(ReservationTripDto trip) => $"{trip.Origin.City} → {trip.Destination.City}";

    /// <summary>The Turkish label of the status shown to the model and the user. The distinction between "Taslak" and "kesinleşti" is spelled out here.</summary>
    public static string StatusText(ReservationStatus status) => status switch
    {
        ReservationStatus.Draft => "taslak: onay ve ödeme bekliyor, kesinleşmedi",
        ReservationStatus.PendingPayment => "ödeme bekliyor: kesinleşmedi",
        ReservationStatus.Confirmed => "kesinleşti: ödendi",
        ReservationStatus.Cancelled => "iptal edildi",
        ReservationStatus.Expired => "süresi doldu: koltuklar serbest bırakıldı",
        _ => status.ToString(),
    };

    public static JsonObject Trip(ReservationTripDto trip) => new()
    {
        ["trip_id"] = trip.Id.ToString(),
        ["company"] = trip.Company.Name,
        ["origin"] = $"{trip.Origin.City} ({trip.Origin.StationName})",
        ["destination"] = $"{trip.Destination.City} ({trip.Destination.StationName})",
        ["departure"] = Local(trip.DepartureAt),
        ["arrival"] = Local(trip.ArrivalAt),
    };

    public static JsonArray Seats(ReservationDto reservation)
    {
        var seats = new JsonArray();

        foreach (var item in reservation.Items.OrderBy(i => i.SeatNumber))
        {
            seats.Add(new JsonObject
            {
                ["seat_number"] = item.SeatNumber,
                ["is_window"] = item.IsWindow,
                ["is_single"] = item.IsSingle,
                ["price_try"] = item.Price,
            });
        }

        return seats;
    }
}
