using System.Text.Json;
using Microsoft.Extensions.AI;

namespace TripWise.AI.Assistant.Tools;

/// <summary>
/// Asistan araçlarının tabanı. <see cref="AIFunction"/>, Microsoft.Extensions.AI'ın "modelin çağırabileceği
/// fonksiyon" soyutlamasıdır; Agent Framework araçları bu tiple alır.
/// </summary>
/// <remarks>
/// Araçlar <c>AIFunctionFactory.Create(metot)</c> ile de üretilebilirdi (şema metot imzasından çıkarılır). Burada
/// elle yazıldı, çünkü: (1) parametre adları ve biçimleri değerlendirme setiyle ortak bir sözleşmedir
/// (<c>origin_city</c>, <c>time_window</c> ...), imzadan türetilen şemaya bırakılmaz; (2) otomatik bağlamada model
/// yanlış tipte değer gönderirse çağrı araca hiç ulaşmadan genel bir hatayla düşer; burada her parametre sunucuda
/// doğrulanır ve modele neyi düzelteceğini söyleyen bir hata döner.
/// Yeni araç (ör. ikinci aşamadaki <c>create_reservation_draft</c>) eklemek: bu sınıftan türet, installer'a kaydet.
/// </remarks>
internal abstract class AssistantTool : AIFunction
{
    private JsonElement? _schema;

    /// <summary>Parametrelerin JSON Schema tanımı; modele aynen gönderilir.</summary>
    protected abstract string SchemaJson { get; }

    public override JsonElement JsonSchema => _schema ??= JsonDocument.Parse(SchemaJson).RootElement.Clone();

    /// <summary>Aracı çalıştırır. Beklenen hatalar (geçersiz parametre, kayıt yok) exception değil <see cref="ToolOutput.Error"/> olarak döner.</summary>
    public abstract Task<ToolOutput> ExecuteAsync(ToolArguments arguments, CancellationToken cancellationToken);

    // Çerçevenin çağırdığı giriş noktası. Dönen ToolOutput, AssistantAgent'taki fonksiyon ara katmanında kaydedilir
    // ve modele yalnızca Json alanı verilir.
    protected sealed override async ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken) =>
        await ExecuteAsync(new ToolArguments(arguments), cancellationToken);
}
