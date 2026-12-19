namespace ClipSprite.Spikes.M0.Scenarios;

/// <summary>
/// Crosses one WM_CLIPBOARDUPDATE from the message window to the scenario thread.
/// </summary>
/// <remarks>
/// <see cref="Pulse"/> is called from the window procedure. It does three things
/// only - increment a counter, stamp nothing, and release a semaphore - because
/// the product requirement is that the notification path performs no clipboard
/// work whatsoever. In particular it never opens the clipboard: doing so inside
/// the WM_CLIPBOARDUPDATE handler would deadlock against the process that just
/// took ownership if that process is still touching the clipboard.
/// </remarks>
public sealed class ClipboardUpdateSignal
{
    private readonly SemaphoreSlim _semaphore = new(0, int.MaxValue);
    private int _count;

    /// <summary>Number of notifications seen so far (never reset by waiting).</summary>
    public int Count => Volatile.Read(ref _count);

    public void Pulse()
    {
        Interlocked.Increment(ref _count);
        try
        {
            _semaphore.Release();
        }
        catch (SemaphoreFullException)
        {
            // Cannot happen with int.MaxValue, but a lost pulse must never crash
            // the window procedure.
        }
    }

    /// <summary>Waits for the next notification. False on timeout.</summary>
    public async Task<bool> WaitAsync(int milliseconds) =>
        await _semaphore.WaitAsync(milliseconds).ConfigureAwait(false);

    /// <summary>Blocking wait for the next notification. False on timeout.</summary>
    public bool Wait(int milliseconds) => _semaphore.Wait(milliseconds);

    /// <summary>Discards queued notifications (used to start a measurement clean).</summary>
    public int Drain()
    {
        var drained = 0;
        while (_semaphore.Wait(0))
        {
            drained++;
        }

        return drained;
    }

    public void ResetCount() => Volatile.Write(ref _count, 0);
}
