namespace TripWise.Infrastructure.Knowledge;

/// <summary>
/// Aynı anda tek içe aktarma çalışsın diye süreç çapında kilit (açılıştaki otomatik çalıştırma ile yöneticinin
/// tetiklediği istek çakışabilir). Tek API örneği için yeterlidir; birden çok örnek olsaydı Redis kilidi gerekirdi.
/// </summary>
internal sealed class IngestionLock : IDisposable
{
    private readonly SemaphoreSlim _semaphore = new(1, 1);

    /// <summary>Kilit boşsa alır ve true döner; doluysa beklemeden false döner.</summary>
    public bool TryEnter() => _semaphore.Wait(0);

    public void Exit() => _semaphore.Release();

    public void Dispose() => _semaphore.Dispose();
}
