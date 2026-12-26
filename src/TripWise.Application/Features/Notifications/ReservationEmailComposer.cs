using System.Globalization;
using System.Net;
using System.Text;
using TripWise.Application.Common.Time;
using TripWise.Application.Features.Reservations;

namespace TripWise.Application.Features.Notifications;

/// <summary>
/// Produces the text of the ticket and cancellation e-mails. Each e-mail carries two bodies: plain text and HTML; the e-mail
/// client picks the one it can display. They are pure functions (no database, clock or network), so they are covered by unit tests.
/// </summary>
internal static class ReservationEmailComposer
{
    // Formatting is done by hand: "1.250,00 TL" and "27 Aralık 2026" come out even if the container has no culture data (ICU).
    private static readonly string[] Months =
        ["Ocak", "Şubat", "Mart", "Nisan", "Mayıs", "Haziran", "Temmuz", "Ağustos", "Eylül", "Ekim", "Kasım", "Aralık"];

    private static readonly string[] Days = ["Pazar", "Pazartesi", "Salı", "Çarşamba", "Perşembe", "Cuma", "Cumartesi"];

    private static readonly NumberFormatInfo TurkishNumbers = new()
    {
        NumberDecimalSeparator = ",",
        NumberGroupSeparator = ".",
        NumberGroupSizes = [3],
    };

    public static EmailMessage TicketIssued(Guid outboxMessageId, string to, ReservationDto reservation)
    {
        var route = Route(reservation);
        var departure = FormatDateTime(reservation.Trip.DepartureAt);
        var total = FormatMoney(reservation.TotalAmount, reservation.Currency);

        var text = new StringBuilder()
            .AppendLine("Merhaba,")
            .AppendLine()
            .AppendLine("Ödemeniz alındı, biletiniz hazır. İyi yolculuklar dileriz.")
            .AppendLine()
            .AppendLine(CultureInfo.InvariantCulture, $"PNR: {reservation.Pnr}")
            .AppendLine(CultureInfo.InvariantCulture, $"Firma: {reservation.Trip.Company.Name}")
            .AppendLine(CultureInfo.InvariantCulture, $"Sefer: {route}")
            .AppendLine(CultureInfo.InvariantCulture, $"Kalkış: {departure} ({reservation.Trip.Origin.StationName})")
            .AppendLine(CultureInfo.InvariantCulture, $"Varış: {FormatDateTime(reservation.Trip.ArrivalAt)} ({reservation.Trip.Destination.StationName})")
            .AppendLine()
            .AppendLine("Biletler:");

        foreach (var item in reservation.Items)
        {
            text.AppendLine(
                CultureInfo.InvariantCulture,
                $"- Koltuk {item.SeatNumber} · {PassengerName(item)} · Bilet no: {item.TicketNumber} · {FormatMoney(item.Price, reservation.Currency)}");
        }

        text.AppendLine()
            .AppendLine(CultureInfo.InvariantCulture, $"Toplam: {total}")
            .AppendLine()
            .AppendLine("Saatler Türkiye saatiyledir. Kalkıştan en az 30 dakika önce terminalde olmanızı öneririz.")
            .AppendLine("İptal ve iade koşulları firmaya ve kalkışa kalan süreye göre değişir; rezervasyonlarım sayfasından görebilirsiniz.")
            .AppendLine()
            .AppendLine("TripWise");

        var rows = new StringBuilder();

        foreach (var item in reservation.Items)
        {
            rows.Append(CultureInfo.InvariantCulture, $"<tr><td>{item.SeatNumber}</td><td>{Html(PassengerName(item))}</td><td>{Html(item.TicketNumber)}</td><td>{Html(FormatMoney(item.Price, reservation.Currency))}</td></tr>");
        }

        var html = $"""
            <!doctype html>
            <html lang="tr">
            <body style="font-family: Arial, sans-serif; color: #1f2933;">
              <h2>Biletiniz hazır</h2>
              <p>Ödemeniz alındı. İyi yolculuklar dileriz.</p>
              <p><strong>PNR:</strong> {Html(reservation.Pnr)}<br>
                 <strong>Firma:</strong> {Html(reservation.Trip.Company.Name)}<br>
                 <strong>Sefer:</strong> {Html(route)}<br>
                 <strong>Kalkış:</strong> {Html(departure)} ({Html(reservation.Trip.Origin.StationName)})<br>
                 <strong>Varış:</strong> {Html(FormatDateTime(reservation.Trip.ArrivalAt))} ({Html(reservation.Trip.Destination.StationName)})</p>
              <table cellpadding="6" cellspacing="0" border="1" style="border-collapse: collapse;">
                <thead><tr><th>Koltuk</th><th>Yolcu</th><th>Bilet no</th><th>Ücret</th></tr></thead>
                <tbody>{rows}</tbody>
              </table>
              <p><strong>Toplam:</strong> {Html(total)}</p>
              <p style="color: #52606d; font-size: 13px;">Saatler Türkiye saatiyledir. Kalkıştan en az 30 dakika önce terminalde olmanızı öneririz.</p>
            </body>
            </html>
            """;

        return new EmailMessage(
            MessageIdFor(outboxMessageId),
            to,
            $"Biletiniz hazır: {reservation.Pnr} · {route}, {FormatDate(reservation.Trip.DepartureAt)}",
            text.ToString(),
            html);
    }

    public static EmailMessage ReservationCancelled(Guid outboxMessageId, string to, ReservationDto reservation, ReservationCancelledMessage cancellation)
    {
        var route = Route(reservation);
        var departure = FormatDateTime(reservation.Trip.DepartureAt);
        var paid = FormatMoney(cancellation.PaidAmount, cancellation.Currency);
        var deduction = FormatMoney(cancellation.DeductionAmount, cancellation.Currency);
        var refund = FormatMoney(cancellation.RefundAmount, cancellation.Currency);
        var percent = cancellation.DeductionPercent.ToString("0.##", TurkishNumbers);

        var refundNote = cancellation.RefundAmount > 0
            ? "İade tutarı ödeme yaptığınız karta gönderildi; hesabınıza yansıması bankanıza göre birkaç iş günü sürebilir."
            : "Firmanın iptal koşulları gereği bu iptal için iade yapılmadı.";

        var text = new StringBuilder()
            .AppendLine("Merhaba,")
            .AppendLine()
            .AppendLine("Rezervasyonunuz iptal edildi; aşağıdaki biletler artık geçerli değildir.")
            .AppendLine()
            .AppendLine(CultureInfo.InvariantCulture, $"PNR: {reservation.Pnr}")
            .AppendLine(CultureInfo.InvariantCulture, $"Firma: {reservation.Trip.Company.Name}")
            .AppendLine(CultureInfo.InvariantCulture, $"Sefer: {route}")
            .AppendLine(CultureInfo.InvariantCulture, $"Kalkış: {departure}")
            .AppendLine()
            .AppendLine("İptal edilen biletler:");

        foreach (var item in reservation.Items)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"- Koltuk {item.SeatNumber} · {PassengerName(item)} · Bilet no: {item.TicketNumber}");
        }

        text.AppendLine()
            .AppendLine(CultureInfo.InvariantCulture, $"Ödenen tutar: {paid}")
            .AppendLine(CultureInfo.InvariantCulture, $"Kesinti (%{percent}): {deduction}")
            .AppendLine(CultureInfo.InvariantCulture, $"İade tutarı: {refund}")
            .AppendLine()
            .AppendLine(refundNote)
            .AppendLine()
            .AppendLine("TripWise");

        var rows = new StringBuilder();

        foreach (var item in reservation.Items)
        {
            rows.Append(CultureInfo.InvariantCulture, $"<tr><td>{item.SeatNumber}</td><td>{Html(PassengerName(item))}</td><td>{Html(item.TicketNumber)}</td></tr>");
        }

        var html = $"""
            <!doctype html>
            <html lang="tr">
            <body style="font-family: Arial, sans-serif; color: #1f2933;">
              <h2>Rezervasyonunuz iptal edildi</h2>
              <p>Aşağıdaki biletler artık geçerli değildir.</p>
              <p><strong>PNR:</strong> {Html(reservation.Pnr)}<br>
                 <strong>Firma:</strong> {Html(reservation.Trip.Company.Name)}<br>
                 <strong>Sefer:</strong> {Html(route)}<br>
                 <strong>Kalkış:</strong> {Html(departure)}</p>
              <table cellpadding="6" cellspacing="0" border="1" style="border-collapse: collapse;">
                <thead><tr><th>Koltuk</th><th>Yolcu</th><th>Bilet no</th></tr></thead>
                <tbody>{rows}</tbody>
              </table>
              <p><strong>Ödenen tutar:</strong> {Html(paid)}<br>
                 <strong>Kesinti (%{Html(percent)}):</strong> {Html(deduction)}<br>
                 <strong>İade tutarı:</strong> {Html(refund)}</p>
              <p style="color: #52606d; font-size: 13px;">{Html(refundNote)}</p>
            </body>
            </html>
            """;

        return new EmailMessage(
            MessageIdFor(outboxMessageId),
            to,
            $"Rezervasyonunuz iptal edildi: {reservation.Pnr} · {route}, {FormatDate(reservation.Trip.DepartureAt)}",
            text.ToString(),
            html);
    }

    /// <summary>A stable <c>Message-ID</c> derived from the outbox row: it stays the same on a resend.</summary>
    internal static string MessageIdFor(Guid outboxMessageId) => $"{outboxMessageId:N}@outbox.tripwise.local";

    internal static string FormatMoney(decimal amount, string currency) =>
        $"{amount.ToString("#,##0.00", TurkishNumbers)} {(currency == "TRY" ? "TL" : currency)}";

    /// <summary>Writes a UTC instant in Turkey time: "27 Aralık 2026 Pazar 21:30".</summary>
    internal static string FormatDateTime(DateTime utc)
    {
        var local = TurkeyTime.ToLocal(utc);
        return string.Create(CultureInfo.InvariantCulture, $"{local.Day} {Months[local.Month - 1]} {local.Year} {Days[(int)local.DayOfWeek]} {local:HH\\:mm}");
    }

    internal static string FormatDate(DateTime utc)
    {
        var local = TurkeyTime.ToLocal(utc);
        return string.Create(CultureInfo.InvariantCulture, $"{local.Day} {Months[local.Month - 1]} {local.Year}");
    }

    private static string Route(ReservationDto reservation) => $"{reservation.Trip.Origin.City} → {reservation.Trip.Destination.City}";

    private static string PassengerName(ReservationItemDto item) =>
        item.Passenger is { } passenger ? $"{passenger.FirstName} {passenger.LastName}" : "Yolcu";

    // User-supplied text such as the passenger name is written HTML-escaped; otherwise a <script> typed into the
    // name field would end up inside the e-mail.
    private static string Html(string? value) => WebUtility.HtmlEncode(value ?? string.Empty);
}
