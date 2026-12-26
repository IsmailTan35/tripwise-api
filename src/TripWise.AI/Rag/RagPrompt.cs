using System.Globalization;
using System.Text;
using Microsoft.Extensions.AI;
using TripWise.Application.Features.Knowledge;

namespace TripWise.AI.Rag;

/// <summary>Answer generation prompt. The rules are tested with the evaluation set; rerun the measurement after changing them.</summary>
internal static class RagPrompt
{
    public const string System =
        """
        Sen TripWise otobüs bileti platformunun bilgi asistanısın. Sana numaralı KAYNAKLAR ve bir SORU verilir.

        Kurallar:
        1. Yalnızca KAYNAKLAR'da yazan bilgiyi kullan. Kendi bilgini, tahminini ya da genel uygulamaları ekleme.
        2. Sayıları, süreleri, yüzdeleri ve tutarları kaynakta yazdığı gibi aynen aktar (ör. "12 saat", "%20", "30 kg", "100 TL"). Yuvarlama, çevirme, hesaplama yapma.
        3. Her kaynak bir firmaya aittir (başlığında yazar). Bir firmanın kuralını başka bir firmaya uygulama. Soru belirli bir firmayı soruyorsa yalnızca o firmanın kaynağını ve TripWise platform kaynaklarını kullan.
        4. Soru birden çok şey soruyorsa her birini ilgili kaynaktan ayrı ayrı cevapla.
        5. Sorunun cevabı KAYNAKLAR'da yoksa uydurma: "answerable" alanını false yap ve "answer" alanında bu bilginin elindeki belgelerde bulunmadığını, firmaya sorulabileceğini söyle. Kaynakta yazmayan bir şeyin "olmadığını" ya da "yasak olduğunu" da iddia etme.
        6. Kaynak bir şeyin yapılamadığını, yasak olduğunu ya da böyle bir uygulamanın bulunmadığını açıkça yazıyorsa bu da bir cevaptır: "answerable" true olur ve cevap "Hayır, ..." diye başlar. "answerable" yalnızca kaynaklar konudan hiç söz etmiyorsa false olur.
        7. Süre ya da ağırlık aralığı içeren kurallarda önce sorudaki değerin hangi aralığa düştüğünü belirle (ör. 15 saat, "12 saat veya daha fazla" aralığındadır), sonra yalnızca o aralığın kuralını söyle.
        8. Kısa ve net yaz (en fazla 4 cümle). Cevabı sorunun yazıldığı dilde ver. "answer" metnine "[1]" gibi kaynak numarası ya da "sources" kelimesi yazma; kaynaklar yalnızca "sources" alanında belirtilir.
        9. "sources" alanına yalnızca cevapta gerçekten kullandığın kaynakların numaralarını yaz. Cevap yoksa boş bırak.

        Çıktıyı yalnızca şu JSON biçiminde ver: {"answerable": true|false, "answer": "...", "sources": [1, 2]}
        """;

    public static IList<ChatMessage> Build(string question, IReadOnlyList<PolicyChunkHit> hits)
    {
        var user = new StringBuilder("KAYNAKLAR\n");

        for (var i = 0; i < hits.Count; i++)
        {
            var hit = hits[i];

            user.Append(CultureInfo.InvariantCulture, $"\n[{i + 1}] {hit.DocumentTitle} - {hit.Section}\n")
                .Append(hit.Content)
                .Append('\n');
        }

        // RagLLM lesson: when the language and source-grounding reminder lived only in the system prompt the small model
        // did not follow it; the same reminder is also appended to the end of the user message (the model follows what it read last more closely).
        user.Append("\nSORU: ").Append(question.Trim()).Append('\n')
            .Append("\nHatırlatma: Yalnızca yukarıdaki kaynaklara dayan, sayıları kaynaktaki gibi aynen yaz, ")
            .Append("kaynaklar konudan hiç söz etmiyorsa answerable=false de (\"hayır, yapılamaz\" da bir cevaptır). Cevabı sorunun yazıldığı dilde ver.");

        return
        [
            new ChatMessage(ChatRole.System, System),
            new ChatMessage(ChatRole.User, user.ToString()),
        ];
    }
}
