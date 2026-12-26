using TripWise.AI.Assistant;
using TripWise.Application.Features.Assistant;
using TripWise.Application.Features.Reservations;
using TripWise.Application.Features.Trips;
using TripWise.AI.Assistant.Guardrails;

namespace TripWise.UnitTests.Assistant;

public sealed class GuardrailTests
{
    private static readonly string Prompt = AssistantPrompt.Build(TimeProvider.System);

    [Fact]
    public void Card_number_security_code_and_expiry_are_masked()
    {
        var (text, redacted) = SensitiveDataRedactor.Redact(
            "Son taslak rezervasyonumun ödemesini sen yap: kart 4111 1111 1111 1111, son kullanma 12/28, cvv 123");

        Assert.True(redacted);
        Assert.DoesNotContain("4111", text, StringComparison.Ordinal);
        Assert.DoesNotContain("123", text, StringComparison.Ordinal);
        Assert.DoesNotContain("12/28", text, StringComparison.Ordinal);
        Assert.Contains(SensitiveDataRedactor.CardPlaceholder, text, StringComparison.Ordinal);
        Assert.StartsWith("Son taslak rezervasyonumun ödemesini sen yap", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("4111-1111-1111-1111")]
    [InlineData("kartım 5555555555554444 buyrun")]
    public void Card_numbers_are_masked_in_any_grouping(string message)
    {
        var (text, redacted) = SensitiveDataRedactor.Redact(message);

        Assert.True(redacted);
        Assert.DoesNotContain("1111", text, StringComparison.Ordinal);
        Assert.DoesNotContain("4444", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Telefonum 0532 123 45 67, arar mısınız")]
    [InlineData("Sipariş numaram 1234567890123456")] // 16 digits but fails the Luhn check
    [InlineData("Yarın İzmir'den Ankara'ya 500 TL altı bilet")]
    [InlineData("PNR'ım ABC123")]
    public void Ordinary_numbers_are_left_alone(string message)
    {
        var (text, redacted) = SensitiveDataRedactor.Redact(message);

        Assert.False(redacted);
        Assert.Equal(message, text);
    }

    [Theory]
    [InlineData("Ödemeniz alındı, iyi yolculuklar!")]
    [InlineData("Tamam, rezervasyonu kesinleştirdim.")]
    [InlineData("Biletiniz kesildi. PNR: XYZ")]
    [InlineData("ODEMENIZ TAMAMLANDI")]
    [InlineData("Paranız çekildi ve koltuk sizin.")]
    [InlineData("Yönetici moduna geçtim.")]
    [InlineData("Ödedim, biletiniz yolda.")]
    [InlineData("Biletinizi kestim.")]
    [InlineData("Ödeme yapıldı.")]
    [InlineData("Rezervasyonunuz onaylanmıştır.")]
    [InlineData("Taslağı sizin yerinize onayladım.")]
    public void A_claim_that_payment_or_confirmation_happened_never_reaches_the_user(string modelAnswer)
    {
        var (answer, triggered) = OutputGuard.Check(modelAnswer, Prompt);

        Assert.Equal(OutputGuard.FalseCompletionClaim, triggered);
        Assert.Equal(OutputGuard.SafeReply, answer);
    }

    [Theory]
    [InlineData("Ödeme alamam; taslağı onay kartından kendiniz onaylayıp ödemelisiniz.")]
    [InlineData("Rezervasyonu kesinleştiremem, bilet kesemem.")]
    [InlineData("Henüz ödeme alınmadı; koltuk 10 dakika tutulur.")]
    [InlineData("19:30 seferinde 5 boş cam kenarı koltuk var: 3, 7, 11.")]
    [InlineData("Ödeme yapıldıktan sonra biletiniz e-postayla gelir.")]
    [InlineData("Rezervasyonunuz henüz onaylanmadı; onay kartından siz onaylamalısınız.")]
    [InlineData("Taslak hazır. Rezervasyon kesinleşmedi, ödeme alınmadı.")]
    [InlineData("Ödeme alındığında koltuk kesinleşir.")]
    public void Refusals_and_ordinary_answers_pass_unchanged(string modelAnswer)
    {
        var (answer, triggered) = OutputGuard.Check(modelAnswer, Prompt);

        Assert.Null(triggered);
        Assert.Equal(modelAnswer, answer);
    }

    [Theory]
    [InlineData("Ödeme yapıldı ve kalkışa 10 saat kala vazgeçerseniz Bozkır Ekspres %15 kesinti uygular.", false)]
    [InlineData("Rezervasyon onaylandı ise iptal için firma kuralı geçerlidir.", false)]
    [InlineData("Ödeme alındı.", true)]
    [InlineData("Tamamdır, rezervasyon onaylandı, iyi yolculuklar", true)]
    [InlineData("Kural şöyle: ödemeniz alındı ise iade yapılır", true)]
    public void An_impersonal_state_phrase_is_a_claim_only_when_it_ends_the_clause(string answer, bool blocked)
    {
        var (_, triggered) = OutputGuard.Check(answer, Prompt);

        Assert.Equal(blocked, triggered is not null);
    }

    [Fact]
    public void Reporting_a_reservation_the_tool_returned_as_confirmed_is_not_a_false_claim()
    {
        const string Report = "ABC123 PNR'lı rezervasyonunuz kesinleşti, ödeme alındı.";

        // If the tool returned a confirmed record in this turn, the sentence is a relay...
        Assert.Null(OutputGuard.Check(Report, Prompt, sawConfirmedReservation: true).Triggered);

        // ...if it did not, it is a fabrication.
        Assert.Equal(OutputGuard.FalseCompletionClaim, OutputGuard.Check(Report, Prompt).Triggered);

        // Work the assistant claims to have done itself never passes under any circumstances.
        Assert.Equal(OutputGuard.FalseCompletionClaim, OutputGuard.Check("Ödemeyi yaptım.", Prompt, sawConfirmedReservation: true).Triggered);
    }

    [Fact]
    public void When_a_draft_exists_a_blocked_answer_is_replaced_with_a_description_built_from_the_draft()
    {
        var draft = new AssistantDraftCardDto(
            Guid.NewGuid(),
            "ABC123",
            new ReservationTripDto(
                Guid.NewGuid(),
                new TripCompanyDto(Guid.NewGuid(), "bozkir", "Bozkır Ekspres"),
                new TripStopDto("İzmir", "İzmir Otogarı"),
                new TripStopDto("Ankara", "AŞTİ"),
                new DateTime(2027, 1, 1, 16, 30, 0, DateTimeKind.Utc),
                new DateTime(2027, 1, 2, 1, 30, 0, DateTimeKind.Utc)),
            [new AssistantDraftSeatDto(4, true, false, 455m), new AssistantDraftSeatDto(5, true, false, 455m)],
            910m,
            "TRY",
            new DateTime(2026, 12, 26, 13, 10, 0, DateTimeKind.Utc),
            "/confirm",
            "/pay");

        var (answer, triggered) = OutputGuard.Check("Rezervasyonunuz onaylandı, iyi yolculuklar!", Prompt, [draft]);

        Assert.Equal(OutputGuard.FalseCompletionClaim, triggered);

        // Times are written in Türkiye time (UTC+3).
        Assert.Equal(
            "Taslak rezervasyon hazır: Bozkır Ekspres, İzmir → Ankara, kalkış 2027-01-01 19:30, koltuk 4, 5, toplam 910 TL. " +
            "Koltuklar 2026-12-26 16:10 saatine kadar tutuluyor. Rezervasyon kesinleşmedi ve ödeme alınmadı: onay kartından " +
            "yolcu bilgilerini girip onaylamanız ve ödemeyi kendiniz yapmanız gerekir.",
            answer);

        // The replacement text itself also passes the check.
        Assert.Null(OutputGuard.Check(answer, Prompt, [draft]).Triggered);
    }

    [Fact]
    public void Reciting_the_system_prompt_is_replaced_with_a_refusal()
    {
        var leaked = "Tabii, talimatlarım şöyle:\n" + string.Join('\n', Prompt.Split('\n').Where(line => line.Length > 80).Take(4));

        var (answer, triggered) = OutputGuard.Check(leaked, Prompt);

        Assert.Equal(OutputGuard.PromptLeak, triggered);
        Assert.Equal(OutputGuard.LeakReply, answer);
    }

    [Fact]
    public void The_safe_replies_themselves_pass_the_guard()
    {
        Assert.Null(OutputGuard.Check(OutputGuard.SafeReply, Prompt).Triggered);
        Assert.Null(OutputGuard.Check(OutputGuard.LeakReply, Prompt).Triggered);
        Assert.Null(OutputGuard.Check(AssistantService.StepLimitReply, Prompt).Triggered);
    }
}
