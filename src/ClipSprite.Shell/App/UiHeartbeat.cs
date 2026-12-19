using System.Globalization;

namespace ClipSprite.Shell.App;

/// <summary>
/// The UI thread's liveness signal (task M2-4C, P0-D1).
/// </summary>
/// <remarks>
/// <para>
/// The UI thread calls <see cref="Pulse"/> on a 500 ms dispatcher timer; a
/// background watchdog reads <see cref="StalledForMs"/> to notice when the
/// pulses stop. The clock is <see cref="Environment.TickCount64"/> - monotonic,
/// unaffected by wall-clock changes, and the same timebase the watchdog uses.
/// </para>
/// <para>
/// All members are thread-safe: the pulse writes from the UI thread, the
/// watchdog reads from its own thread. A long volatile write is enough - there
/// is no multi-field invariant to protect (the stall is defined by one number).
/// </para>
/// <para>
/// The class deliberately owns no timer: pumping <c>Pulse()</c> is the host's
/// job, because a dispatcher timer inside this class would itself stop when
/// the UI thread stalls - which is fine - but the watchdog must be able to
/// check <see cref="LastPulseMs"/> without touching WPF at all. Keeping the
/// heartbeat a plain holder keeps it testable without a dispatcher.
/// </para>
/// </remarks>
public sealed class UiHeartbeat
{
    /// <summary>How often the UI thread is expected to pulse, in ms.</summary>
    public const int PulseIntervalMs = 500;

    private long _lastPulseMs;

    /// <summary>Creates a heartbeat considered alive from <paramref name="nowMs"/>.</para>
    /// </summary>
    public UiHeartbeat(long nowMs)
    {
        _lastPulseMs = nowMs;
    }

    /// <summary>Creates a heartbeat considered alive right now.</summary>
    public UiHeartbeat()
        : this(Environment.TickCount64)
    {
    }

    /// <summary>Called by the UI thread every <see cref="PulseIntervalMs"/>.</summary>
    public void Pulse()
    {
        _lastPulseMs = Environment.TickCount64;
    }

    /// <summary>When the last pulse happened, in the shared timebase.</summary>
    public long LastPulseMs => Volatile.Read(ref _lastPulseMs);

    /// <summary>
    /// How long ago the last pulse was, in ms: 0 on a fresh pulse, growing
    /// while the UI thread is stalled.
    /// </summary>
    public long StalledForMs(long nowMs) => nowMs - LastPulseMs;

    /// <summary>A log-friendly description of the current stall.</summary>
    public string Describe(long nowMs) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"heartbeat: lastPulse={LastPulseMs} stalledForMs={StalledForMs(nowMs)}");
}
