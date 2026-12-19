namespace ClipSprite.Core.Clipboard;

/// <summary>
/// Stops one copy from being celebrated twice when the same content comes back
/// around within a short window.
/// </summary>
/// <remarks>
/// <para>
/// Measured defect (owner, 2026-11-14): pasting in some programs rewrites the
/// clipboard with the same content it just read, so the notification that the
/// paste caused could reach the feedback layer seconds after the copy already
/// did. The intent gate covers the plain case (a paste rewrite carries no
/// Ctrl+C), but a rewrite that lands inside the 500 ms chord window would still
/// pass. This type adds the second rule: if the <b>first</b> observation of a
/// content hash was judged intentless, later observations of that same hash are
/// suppressed for the window.
/// </para>
/// <para>
/// The key is the content hash <see cref="Capture.CaptureEvent.ContentHash"/>
/// already carries. Events without a hash (read failure, privacy refusal) do
/// not enter the table at all: there is nothing to compare them by, and letting
/// them share a key would suppress unrelated copies.
/// </para>
/// <para>
/// Bounded on purpose: at most <see cref="Capacity"/> entries, oldest evicted
/// first. A clipboard that churns through unique content must not turn this
/// into a leak.
/// </para>
/// </remarks>
public sealed class FeedbackEchoSuppressor
{
    /// <summary>Default window: long enough for a paste round-trip, short enough not to eat the next copy.</summary>
    public const int DefaultWindowMs = 1500;

    /// <summary>Most hashes remembered at once.</summary>
    public const int Capacity = 32;

    private readonly TimeSpan _window;
    private readonly Func<long> _clock;
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly Queue<string> _order = new();
    private readonly object _gate = new();

    /// <param name="window">How long a first observation keeps suppressing repeats.</param>
    /// <param name="clock">Monotonic milliseconds; the caller owns the clock.</param>
    public FeedbackEchoSuppressor(TimeSpan window, Func<long> clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        if (window < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(window), window, "must not be negative");
        }

        _window = window;
        _clock = clock;
    }

    /// <summary>How many hashes are currently remembered.</summary>
    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _entries.Count;
            }
        }
    }

    /// <summary>
    /// Records this observation and answers whether its feedback must be
    /// silenced as a repeat.
    /// </summary>
    /// <param name="contentHash">The capture event's content hash; null/empty never suppresses.</param>
    /// <param name="hasIntent">The intent gate's verdict for this observation.</param>
    /// <returns>
    /// True only when this hash was first seen inside the window and that first
    /// observation had no intent.
    /// </returns>
    public bool ShouldSuppress(string? contentHash, bool hasIntent)
    {
        if (string.IsNullOrEmpty(contentHash))
        {
            return false;
        }

        lock (_gate)
        {
            var now = _clock();

            if (_entries.TryGetValue(contentHash, out var entry))
            {
                if (now - entry.FirstTickMs <= ToMilliseconds(_window))
                {
                    if (entry.FirstHadNoIntent)
                    {
                        // Keep the original first observation: a burst of
                        // rewrites is still one copy.
                        return true;
                    }

                    return false;
                }

                // The window expired, so this observation starts a new one.
                _entries[contentHash] = new Entry(now, !hasIntent);
                return false;
            }

            if (_entries.Count >= Capacity)
            {
                EvictOldest();
            }

            _entries[contentHash] = new Entry(now, !hasIntent);
            _order.Enqueue(contentHash);
            return false;
        }
    }

    /// <summary>Forgets everything. Used when capture restarts or settings change.</summary>
    public void Reset()
    {
        lock (_gate)
        {
            _entries.Clear();
            _order.Clear();
        }
    }

    private static long ToMilliseconds(TimeSpan window) => (long)window.TotalMilliseconds;

    private void EvictOldest()
    {
        while (_order.Count > 0)
        {
            var oldest = _order.Dequeue();
            if (_entries.Remove(oldest))
            {
                return;
            }
        }

        // The queue and the table can only disagree if a bookkeeping bug is
        // introduced; hard-reset rather than spin.
        _entries.Clear();
        _order.Clear();
    }

    private readonly record struct Entry(long FirstTickMs, bool FirstHadNoIntent);
}
