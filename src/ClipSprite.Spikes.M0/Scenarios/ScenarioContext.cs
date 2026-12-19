using ClipSprite.Platform.Windows.Clipboard;
using ClipSprite.Spikes.M0.Trace;

namespace ClipSprite.Spikes.M0.Scenarios;

/// <summary>Everything a clipboard scenario needs: its trace, its window, its reader.</summary>
public sealed class ScenarioContext
{
    public ScenarioContext(
        string run,
        JsonlTraceWriter trace,
        ClipboardUpdateSignal signal,
        ClipboardReader reader,
        IntPtr windowHandle,
        uint selfProcessId)
    {
        Run = run;
        Trace = trace;
        Signal = signal;
        Reader = reader;
        WindowHandle = windowHandle;
        SelfProcessId = selfProcessId;
    }

    public string Run { get; }

    /// <summary>
    /// Set by a scenario that needs the plumbing to exit with a specific code -
    /// the human stimulus uses it for its uncovered result (exit 4), which is
    /// neither a scenario exception (4 from the catch) nor a failure.
    /// </summary>
    public int? ExitCodeOverride { get; set; }

    public JsonlTraceWriter Trace { get; }

    public ClipboardUpdateSignal Signal { get; }

    public ClipboardReader Reader { get; }

    public IntPtr WindowHandle { get; }

    public uint SelfProcessId { get; }

    /// <summary>
    /// Synchronous clipboard read, used by the scenarios whose every step must
    /// stay on one thread (the edit control requires it).
    /// </summary>
    public (bool Success, string? Text, IReadOnlyList<string> Formats, int Error) ReadNow()
    {
        var success = Reader.TryReadOnceIgnoringPrivacy(WindowHandle, out var text, out var formats, out var error);
        return (success, text, formats is null ? Array.Empty<string>() : formats.ToArray(), error);
    }

    public TraceEvent NewEvent(string name) => new()
    {
        Run = Run,
        Event = name,
        SelfPid = SelfProcessId,
    };

    public void Emit(TraceEvent traceEvent) => Trace.Write(traceEvent);

    /// <summary>Error events emitted so far; the verdict criteria count them.</summary>
    public int ErrorCount => Volatile.Read(ref _errorCount);

    private int _errorCount;

    public void Error(string reason, string? detail = null, int? code = null)
    {
        Interlocked.Increment(ref _errorCount);
        Emit(new TraceEvent
        {
            Run = Run,
            Event = "error",
            SelfPid = SelfProcessId,
            Reason = reason,
            Detail = detail,
            Code = code,
        });
    }

    public void Summary(string detail) =>
        Emit(new TraceEvent
        {
            Run = Run,
            Event = "run-summary",
            SelfPid = SelfProcessId,
            Detail = detail,
            Code = Environment.ExitCode,
        });

    /// <summary>
    /// Fills the clipboard part of an update event from one read result and adds
    /// the fingerprint of the payload when text was captured.
    /// </summary>
    public static void ApplyRead(TraceEvent traceEvent, ClipboardReadResult result, string? text)
    {
        traceEvent.Formats = result.Formats.ToArray();
        traceEvent.ReadMilliseconds = result.ElapsedMilliseconds;
        traceEvent.Kind = result.Success ? "Text" : "Unavailable";

        if (result.Success && text is not null)
        {
            traceEvent.Fingerprint = Core.Clipboard.ClipboardFingerprint.Compute(
                Core.Clipboard.ClipboardPayloadKind.Text,
                System.Text.Encoding.UTF8.GetBytes(text));
        }
    }
}
