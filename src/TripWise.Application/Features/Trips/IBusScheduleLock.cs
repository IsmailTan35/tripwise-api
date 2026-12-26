namespace TripWise.Application.Features.Trips;

/// <summary>
/// Bir otobüsün sefer takvimini, içinde bulunulan transaction bitene kadar kilitler. "Çakışan sefer var mı?"
/// denetimi ile INSERT arasına aynı otobüs için ikinci bir istek giremesin diye kullanılır.
/// </summary>
/// <remarks>
/// Uygulaması Infrastructure'dadır (SQL Server'ın <c>sp_getapplock</c> procedure'ü). Kilit bir satırı değil,
/// bir adı ("otobüs X'in takvimi") kilitler; henüz var olmayan satırlar için satır kilidi alınamaz.
/// </remarks>
public interface IBusScheduleLock
{
    /// <summary>Açık bir transaction içinde çağrılmalıdır; kilit commit ya da rollback ile bırakılır.</summary>
    Task AcquireAsync(Guid busId, CancellationToken cancellationToken);
}
