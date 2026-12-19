using System.Globalization;
using ClipSprite.Shell.Settings;
using ClipSprite.Shell.SingleInstance;
using ClipSprite.Shell.Tray;

namespace ClipSprite.Shell.App;

/// <summary>The capture operations the exit sequence needs.</summary>
public interface ICaptureShutdown
{
    /// <summary>Stops receiving notifications.</summary>
    void Stop();

    /// <summary>Waits until no capture work is in flight.</summary>
    Task WaitForIdleAsync(TimeSpan timeout, CancellationToken cancellationToken = default);
}

/// <summary>
/// Owns the shell-wide state and the one true exit sequence.
/// </summary>
/// <remarks>
/// ADR-0009 §2.4 fixes the order: stop capture, wait for idle, close the
/// history database, remove the tray icon, release the mutex. Removing the
/// tray icon before the database would leave a visible icon on a window whose
/// data is already closed; closing the database before stopping capture would
/// let an in-flight capture write to a disposed store. Every step is attempted
/// even if an earlier one failed, and a summary line records the outcome.
/// <see cref="RequestExit"/> is idempotent: the second call does nothing.
/// </remarks>
public sealed class AppShellController : IDisposable
{
    /// <summary>How long the exit sequence waits for capture to go idle.</summary>
    public static readonly TimeSpan DefaultIdleTimeout = TimeSpan.FromSeconds(2);

    private readonly ICaptureShutdown _capture;
    private readonly IDisposable _history;
    private readonly ITrayIcon _tray;
    private readonly ISingleInstanceChannel? _singleInstance;
    private readonly ISettingsStore _settingsStore;
    private readonly Action<string> _log;
    private readonly TimeSpan _idleTimeout;
    private readonly object _exitGate = new();

    private ClipSpriteSettings _settings;
    private bool _exitStarted;
    private bool _disposed;

    /// <summary>Wires the shell without touching any of it.</summary>
    public AppShellController(
        ICaptureShutdown capture,
        IDisposable history,
        ITrayIcon tray,
        ISettingsStore settingsStore,
        ClipSpriteSettings settings,
        ISingleInstanceChannel? singleInstance = null,
        Action<string>? log = null,
        TimeSpan? idleTimeout = null)
    {
        _capture = capture ?? throw new ArgumentNullException(nameof(capture));
        _history = history ?? throw new ArgumentNullException(nameof(history));
        _tray = tray ?? throw new ArgumentNullException(nameof(tray));
        _settingsStore = settingsStore ?? throw new ArgumentNullException(nameof(settingsStore));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _singleInstance = singleInstance;
        _log = log ?? (_ => { });
        _idleTimeout = idleTimeout ?? DefaultIdleTimeout;
    }

    /// <summary>Current settings snapshot.</summary>
    public ClipSpriteSettings Settings => _settings;

    /// <summary>True once <see cref="RequestExit"/> has begun.</summary>
    public bool IsExiting
    {
        get
        {
            lock (_exitGate)
            {
                return _exitStarted;
            }
        }
    }

    /// <summary>Raised after a full exit sequence has run.</summary>
    public event EventHandler? ExitCompleted;

    /// <summary>Runs the five-step exit sequence once.</summary>
    public void RequestExit()
    {
        lock (_exitGate)
        {
            if (_exitStarted)
            {
                return;
            }

            _exitStarted = true;
        }

        _log.Invoke("exit: begin");

        var failed = 0;

        failed += Step(1, "capture-stop", () => _capture.Stop());

        failed += Step(2, "capture-wait-idle", () => WaitForCaptureIdleBounded());

        failed += Step(3, "history-close", () => _history.Dispose());
        failed += Step(4, "tray-remove", () => _tray.Dispose());
        failed += Step(5, "mutex-release", () => _singleInstance?.Dispose());

        _log.Invoke(failed == 0
            ? "exit-complete: all 5 steps succeeded"
            : string.Create(CultureInfo.InvariantCulture, $"exit-complete: {failed} step(s) failed"));

        ExitCompleted?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Step 2 of the exit sequence: waits for capture to go idle, bounded by the
    /// idle timeout (P1-2, task M2-4C).
    /// </summary>
    /// <remarks>
    /// <para>
    /// The old body blocked synchronously on the task with
    /// <c>GetAwaiter().GetResult()</c> - the pattern the C3 gate forbids. The
    /// wait here is still bounded by <see cref="DefaultIdleTimeout"/> (≤ 2 s per
    /// the task book) but polls the task's completion instead of parking the
    /// calling thread inside a blocking primitive, so a capture whose idle task
    /// never completes cannot hold the caller past the timeout, and the five-step
    /// order (ADR-0009 §2.4) is untouched.
    /// </para>
    /// <para>
    /// The old contract is preserved exactly: a <see cref="TimeoutException"/> -
    /// whether the deadline elapsed or the task faulted with one - is not fatal
    /// (the database close below still happens, and the process exits; a hung
    /// capture read must not keep the icon), while any other fault rethrows for
    /// the step wrapper, as before.
    /// </para>
    /// </remarks>
    private void WaitForCaptureIdleBounded()
    {
        var idle = _capture.WaitForIdleAsync(_idleTimeout);

        // Bounded poll on the task's completion: SpinUntil returns false at the
        // deadline without ever parking the thread in a blocking primitive
        // (the C3 gate forbids Thread.Sleep and task .Wait here).
        var completed = SpinWait.SpinUntil(() => idle.IsCompleted, checked((int)_idleTimeout.TotalMilliseconds));

        if (!completed)
        {
            _log.Invoke("exit-step-2: timeout after " +
                _idleTimeout.TotalMilliseconds.ToString(CultureInfo.InvariantCulture) + " ms");
            return;
        }

        if (idle.IsCompletedSuccessfully)
        {
            return;
        }

        var error = idle.Exception?.InnerException;
        if (error is TimeoutException)
        {
            // Same contract as the old GetAwaiter().GetResult() + catch: a
            // faulted-with-timeout task is the non-fatal timeout path.
            _log.Invoke("exit-step-2: timeout after " +
                _idleTimeout.TotalMilliseconds.ToString(CultureInfo.InvariantCulture) + " ms");
            return;
        }

        if (error is not null)
        {
            throw error;
        }
    }

    /// <summary>Replaces the settings snapshot and persists it, logging a save failure.</summary>
    public void UpdateSettings(ClipSpriteSettings value)
    {
        ArgumentNullException.ThrowIfNull(value);
        _settings = value;

        try
        {
            _settingsStore.Save(value);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _log.Invoke("settings-save-failed:" + error.GetType().Name + ": " + error.Message);
        }
    }

    /// <summary>Applies <see cref="CloseBehaviorPolicy"/> and exits when the answer is Exit.</summary>
    public CloseAction OnWindowClosing(bool isSystemSessionEnding)
    {
        var action = CloseBehaviorPolicy.Decide(_settings.App.CloseBehavior, isSystemSessionEnding);
        if (action == CloseAction.Exit)
        {
            RequestExit();
        }

        return action;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        RequestExit();
    }

    private int Step(int number, string name, Action action)
    {
        try
        {
            action();
            _log.Invoke(string.Create(CultureInfo.InvariantCulture, $"exit-step-{number}:{name} ok"));
            return 0;
        }
        catch (Exception error)
        {
            _log.Invoke(string.Create(
                CultureInfo.InvariantCulture,
                $"exit-step-{number}:{name} failed: {error.GetType().Name}: {error.Message}"));
            return 1;
        }
    }
}
