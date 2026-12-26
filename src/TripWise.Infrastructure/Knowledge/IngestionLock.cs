namespace TripWise.Infrastructure.Knowledge;

/// <summary>
/// Process-wide lock so that only one ingestion runs at a time (the automatic run at startup can collide with a
/// request triggered by an admin). Sufficient for a single API instance; with several instances a Redis lock would be needed.
/// </summary>
internal sealed class IngestionLock : IDisposable
{
    private readonly SemaphoreSlim _semaphore = new(1, 1);

    /// <summary>Takes the lock and returns true if it is free; returns false without waiting if it is held.</summary>
    public bool TryEnter() => _semaphore.Wait(0);

    public void Exit() => _semaphore.Release();

    public void Dispose() => _semaphore.Dispose();
}
