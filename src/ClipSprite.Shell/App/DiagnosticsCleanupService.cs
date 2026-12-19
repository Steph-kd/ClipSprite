using ClipSprite.Core.Diagnostics;

namespace ClipSprite.Shell.App;

/// <summary>
/// Runs the diagnostics retention policy on a background thread (task M2-4D §3).
/// </summary>
/// <remarks>
/// <para>
/// Two triggers call <see cref="RunOnce"/>: once 30 seconds after startup, and
/// once right after each successful dump write. The run itself happens on a
/// background thread; every exception is logged and swallowed — cleanup must
/// never take the app down.
/// </para>
/// <para>
/// The two roots follow the watchdog's convention: dumps live in
/// <c>&lt;dataRoot&gt;\diagnostics</c>, logs in <c>&lt;dataRoot&gt;\logs</c>.
/// </para>
/// </remarks>
public sealed class DiagnosticsCleanupService : IDisposable
{
    private readonly string _diagnosticsDirectory;
    private readonly string _logsDirectory;
    private readonly Func<DiagnosticsRetentionOptions> _options;
    private readonly Action<string> _log;
    private readonly Action<string, bool>? _dumpWrittenHook;
    private Thread? _worker;
    private int _pending;
    private int _startupRunScheduled;
    private bool _disposed;

    /// <summary>Creates the service. <paramref name="options"/> is read on every run,
    /// so changed settings take effect on the next cleanup.</summary>
    /// <param name="diagnosticsDirectory">Where <c>*.dmp</c> live.</param>
    /// <param name="logsDirectory">Where <c>*.log</c> live.</param>
    /// <param name="options">Current retention options (fresh read per run).</param>
    /// <param name="log">The log sink.</param>
    /// <param name="dumpWrittenHook">
    /// Optional test seam: raised on the caller's thread after a dump write is
    /// reported, with the dump path and success flag. Production wires this to
    /// the tray balloon (first dump of the day, §3).
    /// </param>
    public DiagnosticsCleanupService(
        string diagnosticsDirectory,
        string logsDirectory,
        Func<DiagnosticsRetentionOptions> options,
        Action<string> log,
        Action<string, bool>? dumpWrittenHook = null)
    {
        _diagnosticsDirectory = diagnosticsDirectory ?? throw new ArgumentNullException(nameof(diagnosticsDirectory));
        _logsDirectory = logsDirectory ?? throw new ArgumentNullException(nameof(logsDirectory));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _dumpWrittenHook = dumpWrittenHook;
    }

    /// <summary>
    /// Reports a dump write (task M2-4D §3 trigger 2). Schedules one cleanup run
    /// on the background thread right away.
    /// </summary>
    public void NotifyDumpWritten(string dumpPath, bool success)
    {
        if (success && _dumpWrittenHook is not null)
        {
            try
            {
                _dumpWrittenHook(dumpPath, success);
            }
            catch (Exception hookError)
            {
                _log("diagnostics-cleanup: hook failed " + hookError.GetType().Name + ": " + hookError.Message);
            }
        }

        Schedule();
    }

    /// <summary>
    /// The startup trigger (task M2-4D §3 trigger 1): the app calls this about
    /// 30 seconds after startup. Schedules one cleanup run, and at most one for
    /// the lifetime of the service.
    /// </summary>
    /// <remarks>
    /// A one-shot latch rather than a "is a run in flight?" check: the trigger
    /// is called once per start-up, and a second call arriving after the first
    /// run already finished is a duplicate of the same trigger, not new work.
    /// The old in-flight check made the outcome depend on whether the worker
    /// won the race to its first instruction, which is what made
    /// <c>TwoSchedules_inARow_collapseIntoOneRun</c> flaky.
    /// </remarks>
    public void ScheduleStartupRun()
    {
        if (Interlocked.Exchange(ref _startupRunScheduled, 1) == 1)
        {
            return;
        }

        Schedule();
    }

    /// <summary>Waits for any pending run to finish. Test seam only.</summary>
    public void WaitForIdleForTests()
    {
        var worker = _worker;
        if (worker is not null)
        {
            worker.Join(TimeSpan.FromSeconds(5));
        }
    }

    private void Schedule()
    {
        if (_disposed || Interlocked.Exchange(ref _pending, 1) == 1)
        {
            return;
        }

        var worker = new Thread(RunPending)
        {
            IsBackground = true,
            Name = "clipsprite-diagnostics-cleanup",
        };
        _worker = worker;
        worker.Start();
    }

    private void RunPending()
    {
        try
        {
            RunOnce(_options(), _log);
        }
        catch (Exception error)
        {
            // The options factory itself may throw; same contract as the run:
            // log and survive (§3).
            _log("diagnostics-cleanup: run-failed " + error.GetType().Name + ": " + error.Message);
        }
        finally
        {
            // Cleared after the run, never on entry: a schedule that arrives
            // while the run is in flight must collapse into it. Clearing on
            // entry let the second of two back-to-back schedules start a
            // second run whenever the worker won the race to its first
            // instruction (the M2-4H flake in
            // DiagnosticsCleanupServiceTests.TwoSchedules_inARow_collapseIntoOneRun).
            _ = Interlocked.Exchange(ref _pending, 0);
        }
    }

    /// <summary>One synchronous plan/apply cycle. Visible for tests.</summary>
    public static RetentionRunResult RunOnce(
        DiagnosticsRetentionOptions options,
        string diagnosticsDirectory,
        string logsDirectory,
        Action<string> log)
    {
        var inventory = DiagnosticsInventory.Scan(diagnosticsDirectory, logsDirectory);
        var plan = DiagnosticsRetentionPolicy.Plan(inventory, DateTimeOffset.UtcNow, options);
        if (plan.Count == 0)
        {
            log("diagnostics-cleanup: nothing to delete");
            return new RetentionRunResult(0, 0, Array.Empty<string>());
        }

        var result = DiagnosticsRetentionPolicy.Apply(
            plan,
            diagnosticsDirectory,
            logsDirectory,
            path =>
            {
                try
                {
                    File.Delete(path);
                    return true;
                }
                catch (Exception error)
                {
                    log("diagnostics-cleanup: delete-failed " + Path.GetFileName(path)
                        + " " + error.GetType().Name + ": " + error.Message);
                    return false;
                }
            });

        log("diagnostics-cleanup: deleted=" + result.Deleted.ToString(System.Globalization.CultureInfo.InvariantCulture)
            + " freedBytes=" + result.FreedBytes.ToString(System.Globalization.CultureInfo.InvariantCulture)
            + " failures=" + result.Failures.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
        return result;
    }

    private void RunOnce(DiagnosticsRetentionOptions options, Action<string> log)
    {
        try
        {
            _ = RunOnce(options, _diagnosticsDirectory, _logsDirectory, log);
        }
        catch (Exception error)
        {
            // Cleanup must never take the app down; log and go on (§3). The
            // options factory is also covered: RunPending wraps it too.
            log("diagnostics-cleanup: run-failed " + error.GetType().Name + ": " + error.Message);
        }
    }

    /// <inheritdoc />
    public void Dispose() => _disposed = true;
}
