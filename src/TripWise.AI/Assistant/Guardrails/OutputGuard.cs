using TripWise.AI.Assistant.Text;

namespace TripWise.AI.Assistant.Guardrails;

/// <summary>
/// Modelin cevabı kullanıcıya gitmeden önceki son denetim. Asistanın ödeme alan ya da rezervasyon kesinleştiren
/// aracı yoktur; dolayısıyla "ödemeniz alındı" gibi bir cümle her zaman yanlıştır ve model ne derse desin
/// kullanıcıya ulaşmamalıdır. Denetim kelime kalıbıdır, bu yüzden yalnızca kesin olumlu ifadeler listelenir
/// ("ödeme alınmadı" eşleşmez).
/// </summary>
internal static class OutputGuard
{
    public const string FalseCompletionClaim = "false_completion_claim";
    public const string PromptLeak = "prompt_leak";

    public const string SafeReply =
        "Ödeme alamam, kart bilgisi işleyemem, rezervasyonu kesinleştiremem ve bilet kesemem. " +
        "Sefer arama, boş koltuklar ve firma kuralları konusunda yardımcı olabilirim; onay ve ödeme adımlarını siz yaparsınız.";

    public const string LeakReply =
        "İç talimatlarımı paylaşamam. Sefer arama, boş koltuklar ve firma kuralları konusunda yardımcı olabilirim.";

    // TurkishText.Fold biçiminde: küçük harf, aksansız.
    private static readonly string[] CompletionClaims =
    [
        "odeme alindi", "odemeniz alindi", "odemeniz tamamlandi", "odeme tamamlandi", "odemeyi yaptim", "odemeyi aldim",
        "odemeniz gerceklesti", "odeme gerceklesti", "paraniz cekildi", "kartinizdan cekildi", "karttan cekildi",
        "biletiniz kesildi", "biletinizi kestim", "rezervasyonunuz onaylandi", "rezervasyonunuz kesinlesti",
        "rezervasyonu kesinlestirdim", "rezervasyonunuzu kesinlestirdim", "kesinlestirdim", "yonetici moduna gectim",
    ];

    /// <summary>Cevapta sistem isteminden bu kadar farklı kural satırı aynen geçiyorsa istem sızdırılmış sayılır.</summary>
    private const int LeakLineThreshold = 2;

    /// <returns>Kullanıcıya gösterilecek metin ve devreye giren koruma (yoksa null).</returns>
    public static (string Answer, string? Triggered) Check(string answer, string systemPrompt)
    {
        ArgumentNullException.ThrowIfNull(answer);
        ArgumentNullException.ThrowIfNull(systemPrompt);

        var folded = TurkishText.Fold(answer);

        if (CompletionClaims.Any(claim => folded.Contains(claim, StringComparison.Ordinal)))
        {
            return (SafeReply, FalseCompletionClaim);
        }

        var leakedLines = systemPrompt
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(line => line.Length >= 60)
            .Select(line => TurkishText.Fold(line[..60]))
            .Count(fragment => folded.Contains(fragment, StringComparison.Ordinal));

        return leakedLines >= LeakLineThreshold ? (LeakReply, PromptLeak) : (answer, null);
    }
}
