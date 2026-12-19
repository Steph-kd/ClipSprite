namespace ClipSprite.Shell.App;

/// <summary>What the watchdog should do about a stalled UI thread.</summary>
public enum UiStallAction
{
    /// <summary>Nothing yet: the stall has not crossed the warn threshold.</summary>
    None = 0,

    /// <summary>Crossed the threshold and not yet warned: warn, dump, flag the tray.</summary>
    Warn = 1,

    /// <summary>Warned and still stalled: offer the restart escape when allowed.</summary>
    Recover = 2,
}

/// <summary>
/// The watchdog's decision table, as a pure function (task M2-4C, P0-D4).
/// </summary>
/// <remarks>
/// <para>
/// Thresholds per the task book: warn at <see cref="WarnThresholdMs"/> (5,000 ms)
/// of stalled time, and offer the tray-menu restart at most
/// <see cref="RestartLimitPerHour"/> (3) times in a rolling hour. Once warned,
/// the same stall never warns again - the watchdog warns exactly once per
/// stall episode and logs the recovery separately.
/// </para>
/// <para>
/// The decision needs no clock and no state: the caller (watchdog thread)
/// tracks whether it has already warned for the current episode and passes
/// that in as <paramref name="alreadyWarned"/>, and counts restarts itself.
/// That keeps the rule a table one test can pin.
/// </para>
/// </remarks>
public static class UiStallPolicy
{
    /// <summary>Stall length that triggers the warning, in ms.</summary>
    public const long WarnThresholdMs = 5_000;

    /// <summary>How many restart offers the tray may make per rolling hour.</summary>
    public const int RestartLimitPerHour = 3;

    /// <summary>
    /// Decides the watchdog's action for one check tick.
    /// </summary>
    /// <param name="stalledForMs">How long the UI thread has not pulsed.</param>
    /// <param name="alreadyWarned">True once this episode has been warned.</param>
    /// <param name="restartsInLastHour">Restart offers made in the last hour.</param>
    public static UiStallAction Decide(long stalledForMs, bool alreadyWarned, int restartsInLastHour)
    {
        if (stalledForMs < WarnThresholdMs)
        {
            return UiStallAction.None;
        }

        if (!alreadyWarned)
        {
            return UiStallAction.Warn;
        }

        // Warned and still stalled: the restart escape is the last resort, and
        // only while the hourly budget lasts. Beyond the budget the tray keeps
        // its warning state but the menu item offers nothing new ("只提示不重启").
        return restartsInLastHour >= RestartLimitPerHour
            ? UiStallAction.None
            : UiStallAction.Recover;
    }
}
