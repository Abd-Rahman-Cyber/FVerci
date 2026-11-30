namespace Verci.Core;

/// <summary>
/// Serializes background refreshes while retaining one follow-up request when
/// session-change notifications arrive during an in-flight refresh.
/// </summary>
public sealed class CoalescingRefreshGate
{
    private readonly SemaphoreSlim _semaphore = new(1, 1);
    private int _refreshPending;

    public bool TryEnter()
    {
        if (_semaphore.Wait(0)) return true;
        Interlocked.Exchange(ref _refreshPending, 1);
        return false;
    }

    public bool ExitAndCheckPending()
    {
        _semaphore.Release();
        return Interlocked.Exchange(ref _refreshPending, 0) != 0;
    }
}
