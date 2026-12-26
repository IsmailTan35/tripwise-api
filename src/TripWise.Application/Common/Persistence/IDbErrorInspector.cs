namespace TripWise.Application.Common.Persistence;

/// <summary>
/// Veritabanı hatasının türünü söyler. Application katmanı SqlClient'ı tanımaz (mimari testi bunu yasaklar);
/// "bu hata benzersizlik ihlali mi?" sorusunun yanıtı sağlayıcıya özgü hata numarasındadır ve Infrastructure'da okunur.
/// </summary>
public interface IDbErrorInspector
{
    /// <summary>Benzersiz indeks ya da kısıt ihlali (SQL Server 2601 / 2627).</summary>
    bool IsUniqueViolation(Exception exception);

    /// <summary>İşlem kilitlenme (deadlock) kurbanı seçildi (SQL Server 1205); yeniden denenebilir.</summary>
    bool IsDeadlockVictim(Exception exception);
}
