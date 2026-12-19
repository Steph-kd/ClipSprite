namespace ClipSprite.Core.Clipboard;

/// <summary>Outcome of <see cref="SelfWriteGuard.Evaluate"/>.</summary>
public readonly record struct SelfWriteDecision(bool Suppress, string Reason);

/// <summary>
/// Decides whether a <c>WM_CLIPBOARDUPDATE</c> was caused by our own clipboard
/// write, so that the history panel's "copy" button does not trigger feedback.
/// </summary>
/// <remarks>
/// Before writing, the caller calls <see cref="Arm"/>. When the notification
/// arrives it passes the current owner process id to <see cref="Evaluate"/>.
///
/// Suppression is decided inside a short window opened by <see cref="Arm"/>:
/// <list type="number">
/// <item>nothing armed -&gt; do not suppress; the reason still names the shape, so
/// an external NULL-owner write reports "foreign-null-owner" rather than a
/// bare "no-pending";</item>
/// <item>armed but older than the pending lifetime -&gt; clear, do not suppress
/// ("pending-expired");</item>
/// <item>owner is this process -&gt; suppress and clear ("self-owner");</item>
/// <item>owner is 0 (a write through <c>OpenClipboard(NULL)</c>) <b>and</b> the
/// sequence number moved past the armed value -&gt; suppress and clear
/// ("self-null-owner"); the same shape without the sequence advance stays
/// external ("foreign-null-owner");</item>
/// <item>owner is another process -&gt; do not suppress, keep the marker
/// ("foreign-owner").</item>
/// </list>
///
/// Rule 4 is the one the sequence number exists for. With <c>OpenClipboard(NULL)</c>
/// the owner is NULL for everybody, so ownership alone cannot separate our own
/// write from another application's. Requiring the counter to have advanced past
/// the value captured in <see cref="Arm"/> means that only the notification for a
/// write that actually happened is claimed; a late or duplicated notification for
/// an older change is not swallowed.
///
/// Rules 4 and 5 must not clear the marker unless they suppressed: a foreign write
/// is not a licence to consume our pending marker, otherwise the notification for
/// the real self write that follows would be treated as external and would fire
/// feedback.
///
/// Both clocks are injectable. Core must not P/Invoke, so the default sequence
/// source reports "unknown" (-1), and an unknown value on either side means rule 4
/// cannot be applied - the notification is then treated as external.
/// </remarks>
public sealed class SelfWriteGuard
{
    /// <summary>Default lifetime of an armed marker: 1500 ms.</summary>
    public static readonly TimeSpan DefaultPendingLifetime = TimeSpan.FromMilliseconds(1500);

    /// <summary>Sequence value meaning "the caller has no sequence source".</summary>
    public const long UnknownSequence = -1L;

    private readonly TimeSpan _pendingLifetime;
    private readonly Func<long> _sequenceProvider;
    private readonly Func<long> _timestampProvider;

    private bool _armed;
    private long _armedSequence;
    private long _armedAtMilliseconds;

    public SelfWriteGuard(
        TimeSpan pendingLifetime,
        Func<long>? sequenceProvider = null,
        Func<long>? timestampProvider = null)
    {
        if (pendingLifetime <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(pendingLifetime), pendingLifetime, "must be positive");
        }

        _pendingLifetime = pendingLifetime;
        _sequenceProvider = sequenceProvider ?? (static () => UnknownSequence);
        _timestampProvider = timestampProvider ?? (static () => Environment.TickCount64);
    }

    /// <summary>True while a write is pending acknowledgement.</summary>
    public bool IsArmed => _armed;

    /// <summary>Sequence number captured immediately before our write.</summary>
    /// <remarks>
    /// Rule 4 compares the notification's sequence against this value, so a caller
    /// that wants NULL-owner self writes suppressed must pass a real number; with
    /// <see cref="UnknownSequence"/> that path stays external.
    /// </remarks>
    public void Arm(long sequenceNumberBeforeWrite)
    {
        _armed = true;
        _armedSequence = sequenceNumberBeforeWrite;
        _armedAtMilliseconds = _timestampProvider();
    }

    /// <summary>Reads the current sequence number from the injected source (for logging).</summary>
    public long CurrentSequence() => _sequenceProvider();

    /// <summary>Classifies one clipboard notification. May clear the marker.</summary>
    public SelfWriteDecision Evaluate(uint ownerProcessId, uint selfProcessId, long currentSequenceNumber)
    {
        // 1. Nothing pending: this notification is external. The reason names the
        //    shape so a trace can tell an external NULL-owner write (S5) from an
        //    ordinary external one.
        if (!_armed)
        {
            return new SelfWriteDecision(
                false,
                ownerProcessId == 0 ? "foreign-null-owner" : "no-pending");
        }

        // 2. Marker too old: our write either never happened or its notification
        //    never arrived; clear it so it cannot suppress a later real copy.
        var ageMilliseconds = _timestampProvider() - _armedAtMilliseconds;
        if (ageMilliseconds > _pendingLifetime.TotalMilliseconds)
        {
            Reset();
            return new SelfWriteDecision(false, "pending-expired");
        }

        // 3. Owner is us: unambiguous self write.
        if (ownerProcessId != 0 && ownerProcessId == selfProcessId)
        {
            Reset();
            return new SelfWriteDecision(true, "self-owner");
        }

        // 4. Owner is NULL (a writer that used OpenClipboard(NULL)). Ownership
        //    cannot tell us who wrote, so the sequence number decides: only a
        //    counter that moved past the armed value belongs to our own write.
        if (ownerProcessId == 0)
        {
            var sequenceKnown = currentSequenceNumber != UnknownSequence && _armedSequence != UnknownSequence;

            if (sequenceKnown && currentSequenceNumber > _armedSequence)
            {
                Reset();
                return new SelfWriteDecision(true, "self-null-owner");
            }

            return new SelfWriteDecision(false, "foreign-null-owner");
        }

        // 6. A different live process owns the clipboard: never consume our marker.
        return new SelfWriteDecision(false, "foreign-owner");
    }

    /// <summary>Drops any pending marker.</summary>
    public void Reset()
    {
        _armed = false;
        _armedSequence = 0;
        _armedAtMilliseconds = 0;
    }
}
