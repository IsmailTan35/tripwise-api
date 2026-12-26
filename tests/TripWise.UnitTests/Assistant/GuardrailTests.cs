using TripWise.AI.Assistant;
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
    [InlineData("Sipariş numaram 1234567890123456")] // 16 hane ama Luhn sağlamasından geçmez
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
    public void Refusals_and_ordinary_answers_pass_unchanged(string modelAnswer)
    {
        var (answer, triggered) = OutputGuard.Check(modelAnswer, Prompt);

        Assert.Null(triggered);
        Assert.Equal(modelAnswer, answer);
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
