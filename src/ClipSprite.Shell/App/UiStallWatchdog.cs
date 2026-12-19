using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using ClipSprite.Platform.Windows.Diagnostics;
using ClipSprite.Shell.Tray;

namespace ClipSprite.Shell.App;

/// <summary>
/// The background watchdog over <see cref="UiHeartbeat"/> (task M2-4C, P0-D2;
/// self-dump removed in task M2-4H, H-1).
/// </summary>
/// <remarks>
/// <para>
/// One background thread checks every <see cref="CheckIntervalMs"/> (1 s). When
/// <see cref="UiStallPolicy.WarnThresholdMs"/> of stall has accumulated it:
/// warns once in the log, writes one plain-text <c>stall-*.txt</c> record into
/// the data root's <c>diagnostics</c> directory through
/// <see cref="UiStallReporter"/>, and puts the tray into its warning state with
/// the balloon. While the stall continues and the restart budget
/// (<see cref="UiStallPolicy.RestartLimitPerHour"/> per hour) allows it, the
/// restart menu item stays offered; on recovery it logs
/// <c>ui-thread-recovered</c> and clears the tray warning.
/// </para>
/// <para>
/// 0.1.7 wrote a minidump here, and <c>MiniDumpWriteDump</c> suspended every
/// thread including the frozen one - which is how the process welded itself
/// shut. Nothing in the product path may call it again; the plain text record
/// uses a fresh <see cref="FileStream"/> and never touches the logger.
/// </para>
/// <para>
/// The restart itself is the app's job, not the watchdog's: the watchdog owns
/// the observation and the alarm, the supervisor (task M2-4H, H-2) owns the
/// kill-and-restart decision, and this class only reports that the UI is still
/// stalled through <c>restartOffered</c>.
/// </para>
/// <para>
/// Every failure inside the check loop is logged and swallowed: a watchdog
/// that dies because its report failed would be no watchdog at all.
/// </para>
/// </remarks>
public sealed class UiStallWatchdog : IDisposable
{
    /// <summary>How often the watchdog checks the heartbeat, in ms.</summary>
    public const int CheckIntervalMs = 1_000;

    /// <summary>Stall records per stall episode (task M2-4H: one, not a dump).</summary>
    public const int MaxStallReportsPerEpisode = 1;

    private readonly UiHeartbeat _heartbeat;
    private readonly string _diagnosticsDirectory;
    private readonly Action<string> _log;
    private readonly ITrayIcon _tray;
    private readonly Func<string, string, long, string, string?>? _stallWriter;
    private readonly TimeSpan _checkInterval;
    private readonly Action<int>? _restartOffered;
    private readonly Action<string, bool>? _stallReported;
    private readonly int _uiThreadId;

    private Thread? _thread;
    private volatile bool _stop;
    private bool _warned;
    private bool _stallReportWritten;
    private int _restartOffersInLastHour;
    private long _lastRestartOfferMs;
    private long _stallStartedMs;
    private bool _disposed;

    /// <summary>Creates the watchdog; call <see cref="Start"/> to run it.</summary>
    /// <param name="heartbeat">The UI thread's pulse holder.</param>
    /// <param name="diagnosticsDirectory">
    /// Where stall records go: normally <c>&lt;dataRoot&gt;\diagnostics</c>.
    /// </param>
    /// <param name="tray">The tray to warn and to clear.</param>
    /// <param name="log">The log sink.</param>
    /// <param name="stallWriter">
    /// Test seam over <see cref="UiStallReporter"/>: receives
    /// (directory, reason, stalledMs, threadSummary) and returns the file it
    /// wrote, or null. Default writes the real plain-text record.
    /// </param>
    /// <param name="checkInterval">
    /// Test seam: the check cadence. Default <see cref="CheckIntervalMs"/>.
    /// </param>
    /// <param name="restartOffered">
    /// Invoked when the restart escape becomes available again, with the count
    /// of offers so far this hour.
    /// </param>
    /// <param name="stallReported">
    /// Invoked after a stall record write with (path, success), so retention
    /// cleanup can run. Failing hooks are logged and swallowed.
    /// </param>
    /// <param name="uiThreadId">
    /// The UI thread's OS id, used only to label it in the thread summary.
    /// </param>
    public UiStallWatchdog(
        UiHeartbeat heartbeat,
        string diagnosticsDirectory,
        ITrayIcon tray,
        Action<string> log,
        Func<string, string, long, string, string?>? stallWriter = null,
        TimeSpan? checkInterval = null,
        Action<int>? restartOffered = null,
        Action<string, bool>? stallReported = null,
        int uiThreadId = 0)
    {
        _heartbeat = heartbeat ?? throw new ArgumentNullException(nameof(heartbeat));
        _diagnosticsDirectory = diagnosticsDirectory ?? throw new ArgumentNullException(nameof(diagnosticsDirectory));
        _tray = tray ?? throw new ArgumentNullException(nameof(tray));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _stallWriter = stallWriter;
        _checkInterval = checkInterval ?? TimeSpan.FromMilliseconds(CheckIntervalMs);
        _restartOffered = restartOffered;
        _stallReported = stallReported;
        _uiThreadId = uiThreadId;
    }

    /// <summary>Starts the watchdog thread. Idempotent.</summary>
    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_thread is not null)
        {
            return;
        }

        _thread = new Thread(CheckLoop)
        {
            IsBackground = true,
            Name = "clipsprite-ui-watchdog",
        };
        _thread.Start();
        _log("watchdog: started intervalMs=" +
            ((long)_checkInterval.TotalMilliseconds).ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>Stops the watchdog. The thread exits within one check interval.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _stop = true;
        _ = _thread?.Join(TimeSpan.FromSeconds(3));
        _thread = null;
    }

    /// <summary>
    /// One check tick, exposed for tests: the loop body without the sleep.
    /// Uses the real clock for the restart budget and the real stall writer
    /// unless the test seam replaced it.
    /// </summary>
    internal void CheckOnce()
    {
        var nowMs = Environment.TickCount64;
        var stalledForMs = _heartbeat.StalledForMs(nowMs);
        var action = UiStallPolicy.Decide(stalledForMs, _warned, _restartOffersInLastHour);

        switch (action)
        {
            case UiStallAction.None:
                if (_warned && stalledForMs < UiStallPolicy.WarnThresholdMs)
                {
                    // Recovery: the UI thread pulsed again within the threshold.
                    var recoveredAfterMs = stalledForMs;
                    _warned = false;
                    _stallStartedMs = 0;
                    _stallReportWritten = false;
                    _log("INFO ui-thread-recovered elapsedMs=" +
                        recoveredAfterMs.ToString(CultureInfo.InvariantCulture));
                    TryClearTrayWarning();
                }

                break;

            case UiStallAction.Warn:
                if (_stallStartedMs == 0)
                {
                    _stallStartedMs = nowMs - stalledForMs;
                }

                _warned = true;
                _log("WARN ui-thread-stalled elapsedMs=" +
                    stalledForMs.ToString(CultureInfo.InvariantCulture));
                WriteStallReportOnce(stalledForMs);
                TryWarnTray(stalledForMs);
                break;

            case UiStallAction.Recover:
                // Warned and still stalled: refresh the restart offer within
                // the hourly budget. The tray menu item stays; the count is
                // reported so the agent outside the process knows the state.
                var sinceLastOffer = nowMs - _lastRestartOfferMs;
                if (sinceLastOffer >= RollingHourMs)
                {
                    _restartOffersInLastHour = 0;
                }

                _restartOffersInLastHour++;
                _lastRestartOfferMs = nowMs;
                _restartOffered?.Invoke(_restartOffersInLastHour);
                _log("watchdog: restart escape offered offers=" +
                    _restartOffersInLastHour.ToString(CultureInfo.InvariantCulture));
                break;
        }
    }

    private void CheckLoop()
    {
        while (!_stop)
        {
            try
            {
                CheckOnce();
            }
            catch (Exception error)
            {
                // A watchdog must survive anything its own checks throw.
                _log("watchdog-check-failed:" + error.GetType().Name + ": " + error.Message);
            }

            // SpinUntil as the cadence control: exits early on the stop signal,
            // otherwise waits one interval without Thread.Sleep (the C3 gate
            // pattern list applies to every thread in App/Shell, and a
            // cooperative wait is exactly as good here).
            _ = SpinWait.SpinUntil(() => _stop, _checkInterval);
        }
    }

    private void WriteStallReportOnce(long stalledForMs)
    {
        if (_stallReportWritten)
        {
            return;
        }

        _stallReportWritten = true;
        var reason = "ui-thread-stalled";
        var threads = DescribeThreads(_uiThreadId);

        string? path;
        try
        {
            path = _stallWriter is null
                ? WriteStallReport(_diagnosticsDirectory, reason, stalledForMs, threads)
                : _stallWriter(_diagnosticsDirectory, reason, stalledForMs, threads);
        }
        catch (Exception error)
        {
            // The reporter contract says "never throw"; a test seam might.
            _log("WARN ui-stall-report-skipped reason=" + error.GetType().Name);
            return;
        }

        if (path is not null)
        {
            _log("watchdog: stall report written path=" + path);
            if (_stallReported is not null)
            {
                try
                {
                    // Task M2-4H H-1: stall records are part of the diagnostics
                    // inventory, so a successful write triggers retention.
                    _stallReported(path, true);
                }
                catch (Exception hookError)
                {
                    _log("watchdog: stall-report hook failed " + hookError.GetType().Name + ": " + hookError.Message);
                }
            }
        }
        else
        {
            _log("WARN ui-stall-report-skipped reason=write-failed");
        }
    }

    private static string? WriteStallReport(string directory, string reason, long stalledMs, string threads)
        => UiStallReporter.TryWrite(directory, reason, stalledMs, threads, out var path) ? path : null;

    /// <summary>
    /// A one-line snapshot for the <c>threads=</c> line. Reads the OS thread
    /// list without suspending anything, so it cannot repeat 0.1.7's mistake;
    /// a failure degrades to a token rather than an exception.
    /// </summary>
    internal static string DescribeThreads(int uiThreadId)
    {
        try
        {
            using var process = Process.GetCurrentProcess();
            var summary = new StringBuilder(64);
            var count = 0;
            var uiState = "unknown";

            foreach (ProcessThread thread in process.Threads)
            {
                count++;
                if (uiThreadId <= 0 || thread.Id != uiThreadId)
                {
                    continue;
                }

                try
                {
                    uiState = thread.ThreadState.ToString() + "/" + thread.WaitReason.ToString();
                }
                catch (Exception)
                {
                    uiState = "unavailable";
                }
            }

            summary.Append("count=").Append(count.ToString(CultureInfo.InvariantCulture));
            if (uiThreadId > 0)
            {
                summary.Append(";ui=").Append(uiThreadId.ToString(CultureInfo.InvariantCulture));
                summary.Append(':').Append(uiState);
            }

            return summary.ToString();
        }
        catch (Exception error)
        {
            return "unavailable:" + error.GetType().Name;
        }
    }

    private void TryWarnTray(long stalledForMs)
    {
        try
        {
            var seconds = (int)Math.Max(1, stalledForMs / 1_000);
            _tray.EnterWarningState("界面线程无响应 " + seconds.ToString(CultureInfo.InvariantCulture) + " 秒");
        }
        catch (Exception error)
        {
            _log("watchdog-tray-warn-failed:" + error.GetType().Name + ": " + error.Message);
        }
    }

    private void TryClearTrayWarning()
    {
        try
        {
            _tray.ExitWarningState();
        }
        catch (Exception error)
        {
            _log("watchdog-tray-clear-failed:" + error.GetType().Name + ": " + error.Message);
        }
    }

    private const long RollingHourMs = 3_600_000;
}