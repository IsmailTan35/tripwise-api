using TripWise.Application.Features.Notifications;
using TripWise.Application.Features.Reservations;
using TripWise.Application.Features.Trips;
using TripWise.Domain.Reservations;

namespace TripWise.UnitTests.Notifications;

/// <summary>The text of the ticket and cancellation e-mails: a pure function, no database or SMTP needed.</summary>
public sealed class ReservationEmailComposerTests
{
    private static readonly Guid OutboxId = Guid.Parse("0198f3a0-0000-7000-8000-000000000001");

    [Fact]
    public void Ticket_email_lists_pnr_trip_seats_and_ticket_numbers_in_turkish()
    {
        var email = ReservationEmailComposer.TicketIssued(OutboxId, "ayse@example.com", Reservation());

        Assert.Equal("ayse@example.com", email.To);
        Assert.Equal("Biletiniz hazır: ABC123 · İzmir → Ankara, 27 Aralık 2026", email.Subject);

        Assert.Contains("PNR: ABC123", email.TextBody, StringComparison.Ordinal);
        Assert.Contains("Firma: Poyraz Turizm", email.TextBody, StringComparison.Ordinal);
        Assert.Contains("Sefer: İzmir → Ankara", email.TextBody, StringComparison.Ordinal);

        // Departure is 18:30 UTC; the e-mail shows 21:30 in Türkiye time.
        Assert.Contains("Kalkış: 27 Aralık 2026 Pazar 21:30 (İzmir Otogarı)", email.TextBody, StringComparison.Ordinal);
        Assert.Contains("Varış: 28 Aralık 2026 Pazartesi 05:30 (AŞTİ)", email.TextBody, StringComparison.Ordinal);

        Assert.Contains("- Koltuk 7 · Ayşe Yılmaz · Bilet no: TW-ABC123-01 · 650,00 TL", email.TextBody, StringComparison.Ordinal);
        Assert.Contains("- Koltuk 8 · Çağrı Öztürk · Bilet no: TW-ABC123-02 · 600,00 TL", email.TextBody, StringComparison.Ordinal);
        Assert.Contains("Toplam: 1.250,00 TL", email.TextBody, StringComparison.Ordinal);

        Assert.Contains("<td>TW-ABC123-01</td>", email.HtmlBody, StringComparison.Ordinal);
        Assert.Contains("<td>TW-ABC123-02</td>", email.HtmlBody, StringComparison.Ordinal);
        Assert.Contains("lang=\"tr\"", email.HtmlBody, StringComparison.Ordinal);
    }

    [Fact]
    public void Message_id_is_derived_from_the_outbox_row_so_a_resend_carries_the_same_id()
    {
        var first = ReservationEmailComposer.TicketIssued(OutboxId, "ayse@example.com", Reservation());
        var resend = ReservationEmailComposer.TicketIssued(OutboxId, "ayse@example.com", Reservation());
        var other = ReservationEmailComposer.TicketIssued(Guid.NewGuid(), "ayse@example.com", Reservation());

        Assert.Equal("0198f3a0000070008000000000000001@outbox.tripwise.local", first.MessageId);
        Assert.Equal(first.MessageId, resend.MessageId);
        Assert.NotEqual(first.MessageId, other.MessageId);
    }

    [Fact]
    public void User_supplied_text_is_html_encoded()
    {
        var reservation = Reservation(firstName: "<script>alert(1)</script>");

        var email = ReservationEmailComposer.TicketIssued(OutboxId, "ayse@example.com", reservation);

        Assert.DoesNotContain("<script>", email.HtmlBody, StringComparison.Ordinal);
        Assert.Contains("&lt;script&gt;", email.HtmlBody, StringComparison.Ordinal);
    }

    [Fact]
    public void Cancellation_email_states_deduction_and_refund()
    {
        var cancellation = new ReservationCancelledMessage(
            Guid.NewGuid(), "ABC123", Guid.NewGuid(), "ayse@example.com", 1250m, 20m, 250m, 1000m, "TRY", new DateTime(2026, 12, 27, 9, 0, 0, DateTimeKind.Utc));

        var email = ReservationEmailComposer.ReservationCancelled(OutboxId, "ayse@example.com", Reservation(), cancellation);

        Assert.Equal("Rezervasyonunuz iptal edildi: ABC123 · İzmir → Ankara, 27 Aralık 2026", email.Subject);
        Assert.Contains("- Koltuk 7 · Ayşe Yılmaz · Bilet no: TW-ABC123-01", email.TextBody, StringComparison.Ordinal);
        Assert.Contains("Ödenen tutar: 1.250,00 TL", email.TextBody, StringComparison.Ordinal);
        Assert.Contains("Kesinti (%20): 250,00 TL", email.TextBody, StringComparison.Ordinal);
        Assert.Contains("İade tutarı: 1.000,00 TL", email.TextBody, StringComparison.Ordinal);
        Assert.Contains("karta gönderildi", email.TextBody, StringComparison.Ordinal);
    }

    [Fact]
    public void Cancellation_without_refund_says_so()
    {
        var cancellation = new ReservationCancelledMessage(
            Guid.NewGuid(), "ABC123", Guid.NewGuid(), "ayse@example.com", 1250m, 100m, 1250m, 0m, "TRY", new DateTime(2026, 12, 27, 17, 0, 0, DateTimeKind.Utc));

        var email = ReservationEmailComposer.ReservationCancelled(OutboxId, "ayse@example.com", Reservation(), cancellation);

        Assert.Contains("İade tutarı: 0,00 TL", email.TextBody, StringComparison.Ordinal);
        Assert.Contains("iade yapılmadı", email.TextBody, StringComparison.Ordinal);
        Assert.DoesNotContain("karta gönderildi", email.TextBody, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0, "0,00 TL")]
    [InlineData(499.9, "499,90 TL")]
    [InlineData(1234567.5, "1.234.567,50 TL")]
    public void Money_uses_turkish_separators_without_relying_on_culture_data(decimal amount, string expected)
    {
        Assert.Equal(expected, ReservationEmailComposer.FormatMoney(amount, "TRY"));
    }

    private static ReservationDto Reservation(string firstName = "Ayşe") => new()
    {
        Id = Guid.NewGuid(),
        Pnr = "ABC123",
        UserId = Guid.NewGuid(),
        Status = ReservationStatus.Confirmed,
        Source = ReservationSource.Web,
        Trip = new ReservationTripDto(
            Guid.NewGuid(),
            new TripCompanyDto(Guid.NewGuid(), "poyraz", "Poyraz Turizm"),
            new TripStopDto("İzmir", "İzmir Otogarı"),
            new TripStopDto("Ankara", "AŞTİ"),
            new DateTime(2026, 12, 27, 18, 30, 0, DateTimeKind.Utc),
            new DateTime(2026, 12, 28, 2, 30, 0, DateTimeKind.Utc)),
        Items =
        [
            new ReservationItemDto(Guid.NewGuid(), Guid.NewGuid(), 7, true, true, 650m, new ReservationPassengerDto(firstName, "Yılmaz", Gender.Female), "TW-ABC123-01"),
            new ReservationItemDto(Guid.NewGuid(), Guid.NewGuid(), 8, false, false, 600m, new ReservationPassengerDto("Çağrı", "Öztürk", Gender.Male), "TW-ABC123-02"),
        ],
        TotalAmount = 1250m,
        Currency = "TRY",
        ExpiresAt = null,
        CreatedAt = new DateTime(2026, 12, 26, 9, 0, 0, DateTimeKind.Utc),
        ConfirmedAt = new DateTime(2026, 12, 26, 9, 5, 0, DateTimeKind.Utc),
        CancelledAt = null,
        RefundedAmount = 0m,
        ContactEmail = "ayse@example.com",
        ContactPhone = null,
    };
}
