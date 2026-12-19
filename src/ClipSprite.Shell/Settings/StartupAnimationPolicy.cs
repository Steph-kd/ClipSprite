namespace ClipSprite.Shell.Settings;

/// <summary>Whether the opening animation plays, and why (task M2-4H, H-3).</summary>
/// <param name="Play">True only for a manual start.</param>
/// <param name="Reason">The token written into the log.</param>
public readonly record struct StartupAnimationDecision(bool Play, string Reason);

/// <summary>
/// The opening animation's decision table (task M2-4H, H-3).
/// </summary>
/// <remarks>
/// <para>
/// The matrix in the task book is the whole rule set, and it is a decision
/// table rather than a set of heuristics on purpose: 0.1.7 decided by timing
/// and by whatever state the previous process had left behind, so the same
/// start could play or not play from run to run. Here every scenario names the
/// one reason that wins, and the order below is the tie-break when several
/// apply at once (a diagnostic run started by the supervisor is a diagnostic
/// run, and so on).
/// </para>
/// <para>
/// Only a plain manual start plays. A supervisor restart must not, or a crash
/// loop would flash the screen once per restart.
/// </para>
/// </remarks>
public static class StartupAnimationPolicy
{
    /// <summary>Played: the user started the app by hand.</summary>
    public const string ReasonManual = "manual";

    /// <summary>Skipped: relaunched by the supervisor after a stall.</summary>
    public const string ReasonSupervisorRestart = "supervisor-restart";

    /// <summary>Skipped: started from the Run key.</summary>
    public const string ReasonAutostart = "autostart";

    /// <summary>Skipped: the user turned the start-up announcement off.</summary>
    public const string ReasonDisabled = "disabled";

    /// <summary>Skipped: a <c>--diagnose</c> run.</summary>
    public const string ReasonDiagnostics = "diagnostics";

    /// <summary>
    /// The three-argument table the task book fixes. A diagnostic run is
    /// treated as a manual start here; <see cref="Decide(bool, bool, bool, bool)"/>
    /// adds the diagnostic argument.
    /// </summary>
    public static StartupAnimationDecision Decide(
        bool restartedBySupervisor,
        bool autostart,
        bool userDisabled)
        => Decide(restartedBySupervisor, autostart, userDisabled, isDiagnostic: false);

    /// <summary>Decides whether the opening animation plays.</summary>
    /// <param name="restartedBySupervisor">Launched with <c>--restarted-by-supervisor</c>.</param>
    /// <param name="autostart">Launched with <c>--autostart</c>.</param>
    /// <param name="userDisabled"><c>startupAnimation=false</c> in settings.</param>
    /// <param name="isDiagnostic">Launched with <c>--diagnose</c>.</param>
    public static StartupAnimationDecision Decide(
        bool restartedBySupervisor,
        bool autostart,
        bool userDisabled,
        bool isDiagnostic)
    {
        if (isDiagnostic)
        {
            return new StartupAnimationDecision(false, ReasonDiagnostics);
        }

        if (restartedBySupervisor)
        {
            return new StartupAnimationDecision(false, ReasonSupervisorRestart);
        }

        if (autostart)
        {
            return new StartupAnimationDecision(false, ReasonAutostart);
        }

        if (userDisabled)
        {
            return new StartupAnimationDecision(false, ReasonDisabled);
        }

        return new StartupAnimationDecision(true, ReasonManual);
    }

    /// <summary>The log line for a decision: <c>startup-animation: play|skip reason=…</c>.</summary>
    public static string Describe(StartupAnimationDecision decision)
        => "startup-animation: " + (decision.Play ? "play" : "skip") + " reason=" + decision.Reason;
}