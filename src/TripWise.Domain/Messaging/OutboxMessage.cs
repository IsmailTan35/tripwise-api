using TripWise.Domain.Common;

namespace TripWise.Domain.Messaging;

/// <summary>
/// Outbox kaydı: iş verisiyle aynı transaction içinde yazılır, arka plan işi sonradan gönderir.
/// Böylece "rezervasyon onaylandı ama e-posta kuyruğa girmedi" durumu oluşmaz.
/// </summary>
/// <remarks>
/// Bir satır üç durumdan birindedir: bekliyor (<see cref="ProcessedAt"/> ve <see cref="FailedAt"/> boş),
/// gönderildi (<see cref="ProcessedAt"/> dolu) ya da kalıcı olarak başarısız (<see cref="FailedAt"/> dolu).
/// </remarks>
public sealed class OutboxMessage : Entity
{
    /// <summary>Mesaj türü (ör. "ticket.issued"); işleyici bununla seçilir.</summary>
    public required string Type { get; set; }

    /// <summary>JSON gövde.</summary>
    public required string Payload { get; set; }

    public DateTime OccurredAt { get; set; } = DateTime.UtcNow;

    public DateTime? ProcessedAt { get; set; }

    /// <summary>Satırın kaç kez işlenmek üzere alındığı (sahiplenme sayısı).</summary>
    public int Attempts { get; set; }

    /// <summary>
    /// Satırın yeniden alınabileceği en erken an. İki anlamı vardır: işleyici satırı aldığında buraya "kira"
    /// bitişini yazar (o ana kadar başka işleyici satırı görmez); geçici hatada ise bir sonraki deneme zamanını.
    /// </summary>
    public DateTime? NextAttemptAt { get; set; }

    public string? LastError { get; set; }

    /// <summary>
    /// Kalıcı hata: satır bir daha denenmez (ölü mektup). Doluysa <see cref="LastError"/> nedeni taşır; elle
    /// incelenip düzeltildikten sonra bu alan boşaltılarak yeniden kuyruğa alınabilir.
    /// </summary>
    public DateTime? FailedAt { get; set; }

    /// <summary>
    /// Mesajı yazan isteğin W3C iz bağlamı (<c>traceparent</c>). İşleyici kendi izini buna bağlar; böylece ödeme
    /// isteği ile saniyeler sonra giden e-posta aynı izde görünür.
    /// </summary>
    public string? TraceParent { get; set; }
}
