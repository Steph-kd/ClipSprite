namespace ClipSprite.Core.Supervision;

/// <summary>
/// The names, switches and timings shared by the app and the supervisor
/// process (task M2-4H, H-2). Plain constants so the supervisor can depend on
/// this assembly without pulling in any UI stack.
/// </summary>
public static class SupervisorContract
{
    /// <summary>How often the supervisor looks at the heartbeat file, in ms.</summary>
    public const int PollIntervalMs = 2_000;

    /// <summary>Heartbeat age that counts as a stall, in ms (H-2 item 1).</summary>
    public const int StallThresholdMs = 20_000;

    /// <summary>Automatic restarts allowed inside one window.</summary>
    public const int MaxRestartsPerWindow = 3;

    /// <summary>Length of the restart-budget window, in seconds.</summary>
    public const int WindowSeconds = 3_600;

    /// <summary>Exit the watched process tree waits before the kill, in ms.</summary>
    public const int GracefulExitMs = 5_000;

    /// <summary>Time given to a freshly restarted process to write its heartbeat, in ms.</summary>
    public const int FreshHeartbeatGraceMs = 10_000;

    /// <summary>Heartbeat file name inside <c>&lt;dataRoot&gt;\diagnostics</c>.</summary>
    public const string HeartbeatFileName = "heartbeat";

    /// <summary>Marker the app writes at the start of a manual restart.</summary>
    public const string RestartRequestFileName = "supervisor-restart-request";

    /// <summary>Marker the app writes when it exits on purpose.</summary>
    public const string ExitMarkerFileName = "supervisor-exit.marker";

    /// <summary>File carrying the live <c>supervisor.autoRestart</c> switch.</summary>
    public const string AutoRestartFileName = "supervisor-auto-restart";

    /// <summary>Prefix of the per-restart report (<c>supervisor-restart-*.txt</c>).</summary>
    public const string RestartReportPrefix = "supervisor-restart-";

    /// <summary>Prefix of the detect-only report (<c>supervisor-detected-*.txt</c>).</summary>
    public const string DetectedReportPrefix = "supervisor-detected-";

    /// <summary>The give-up notice file name.</summary>
    public const string GiveUpFileName = "supervisor-give-up.txt";

    /// <summary>Argument naming the process under watch.</summary>
    public const string WatchPidSwitch = "--watch-pid";

    /// <summary>Argument naming the heartbeat file.</summary>
    public const string HeartbeatSwitch = "--heartbeat";

    /// <summary>Argument naming the executable to (re)start.</summary>
    public const string ExeSwitch = "--exe";

    /// <summary>Argument naming the restart budget.</summary>
    public const string MaxRestartsSwitch = "--max-restarts";

    /// <summary>Argument naming the budget window in seconds.</summary>
    public const string WindowSecondsSwitch = "--window-seconds";

    /// <summary>Argument naming the exit marker path.</summary>
    public const string MarkerSwitch = "--marker";

    /// <summary>Argument the supervisor passes to the process it restarts.</summary>
    public const string RestartedBySupervisorSwitch = "--restarted-by-supervisor";

    /// <summary>Argument the supervisor passes so the restart does not spawn a second supervisor.</summary>
    public const string SupervisorPidSwitch = "--supervisor-pid";

    /// <summary>App switch asking the supervisor for a manual restart.</summary>
    public const string RestartRequestManual = "manual";
}

/// <summary>What the supervisor should do on one tick (task M2-4H, H-2).</summary>
public enum SupervisorAction
{
    /// <summary>Nothing yet: the process is alive and its heartbeat is fresh.</summary>
    None = 0,

    /// <summary>Kill the tree and start the executable again.</summary>
    Restart = 1,

    /// <summary>Stalled, auto-restart is off: write one detect notice, do not kill.</summary>
    Detected = 2,

    /// <summary>The restart budget for the window is spent: write the give-up notice.</summary>
    GiveUp = 3,

    /// <summary>The watched process exited on its own: the supervisor exits too.</summary>
    ExitNormal = 4,

    /// <summary>The app wrote the exit marker: the supervisor exits too.</summary>
    ExitSignal = 5,
}

/// <summary>One decision plus the token that goes into the log and the report.</summary>
public readonly record struct SupervisorDecision(SupervisorAction Action, string Reason);

/// <summary>
/// The supervisor's pure decision table (task M2-4H, H-2). Rules run in a fixed
/// order so every state has exactly one outcome:
/// a restart request beats everything; a dead process is an exit; an exit
/// marker is an exit; a live process with a fresh heartbeat is a no-op; a
/// stalled process becomes a restart, a detect notice, or a give-up notice
/// depending on the live auto-restart flag and the window budget.
/// </summary>
public static class SupervisorPolicy
{
    /// <summary>Reason token: manual restart requested.</summary>
    public const string ReasonRestartRequested = "restart-requested";

    /// <summary>Reason token: the process exited on its own.</summary>
    public const string ReasonProcessExited = "process-exited";

    /// <summary>Reason token: the app signalled a normal exit.</summary>
    public const string ReasonExitMarker = "exit-marker";

    /// <summary>Reason token: heartbeat fresh.</summary>
    public const string ReasonAlive = "alive";

    /// <summary>Reason token: stalled and auto-restart is off.</summary>
    public const string ReasonAutoRestartOff = "auto-restart-off";

    /// <summary>Reason token: stalled and the window budget is spent.</summary>
    public const string ReasonBudgetSpent = "budget-spent";

    /// <summary>Reason token: stalled and the budget allows a restart.</summary>
    public const string ReasonStalled = "ui-thread-stalled";

    /// <summary>Decides one tick.</summary>
    /// <param name="processAlive">The watched process still runs.</param>
    /// <param name="heartbeatAgeMs">Age of its last heartbeat, in ms.</param>
    /// <param name="autoRestart">The live <c>supervisor.autoRestart</c> switch.</param>
    /// <param name="restartRequested">The app asked for a manual restart.</param>
    /// <param name="exitRequested">The app wrote its exit marker.</param>
    /// <param name="restartsInWindow">Automatic restarts already spent in the window.</param>
    /// <param name="maxRestartsPerWindow">The budget.</param>
    /// <param name="stallThresholdMs">The stall threshold.</param>
    public static SupervisorDecision Decide(
        bool processAlive,
        long heartbeatAgeMs,
        bool autoRestart,
        bool restartRequested,
        bool exitRequested,
        int restartsInWindow,
        int maxRestartsPerWindow,
        int stallThresholdMs)
    {
        if (restartRequested)
        {
            return new SupervisorDecision(SupervisorAction.Restart, ReasonRestartRequested);
        }

        if (!processAlive)
        {
            return exitRequested
                ? new SupervisorDecision(SupervisorAction.ExitSignal, ReasonExitMarker)
                : new SupervisorDecision(SupervisorAction.ExitNormal, ReasonProcessExited);
        }

        if (exitRequested)
        {
            return new SupervisorDecision(SupervisorAction.ExitSignal, ReasonExitMarker);
        }

        if (heartbeatAgeMs <= stallThresholdMs)
        {
            return new SupervisorDecision(SupervisorAction.None, ReasonAlive);
        }

        if (!autoRestart)
        {
            return new SupervisorDecision(SupervisorAction.Detected, ReasonAutoRestartOff);
        }

        if (restartsInWindow >= maxRestartsPerWindow)
        {
            return new SupervisorDecision(SupervisorAction.GiveUp, ReasonBudgetSpent);
        }

        return new SupervisorDecision(SupervisorAction.Restart, ReasonStalled);
    }

    /// <summary>Counts the restart stamps still inside the sliding window.</summary>
    public static int CountInWindow(IEnumerable<long> restartTicksMs, long nowMs, int windowSeconds)
    {
        ArgumentNullException.ThrowIfNull(restartTicksMs);
        var windowMs = Math.Max(1, windowSeconds) * 1_000L;
        var count = 0;
        foreach (var tick in restartTicksMs)
        {
            if (nowMs - tick < windowMs)
            {
                count++;
            }
        }

        return count;
    }
}