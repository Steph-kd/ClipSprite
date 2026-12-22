namespace ClipSprite.Core.Clipboard;

/// <summary>How much evidence counts as "the user asked for this copy".</summary>
public enum CopyIntentMode
{
    /// <summary>
    /// Default. Only a real (non-injected) copy/cut chord (Ctrl+C, Ctrl+X,
    /// Ctrl+Insert, Shift+Delete) within
    /// <see cref="CopyIntentPolicy.IntentWindowMs"/>, or a plain left click in the
    /// very process that then wrote the clipboard, counts. Everything else is
    /// recorded to history but celebrated with nothing.
    /// </summary>
    Strict = 0,

    /// <summary>
    /// Strict, plus: a clipboard change whose owner is the foreground process
    /// counts as intended. This is the escape hatch for applications that copy
    /// from their own menu without a keyboard chord.
    /// </summary>
    Loose = 1,
}

/// <summary>
/// Everything the intent gate needs to know at the instant the clipboard
/// changed.
/// </summary>
/// <param name="NowTickMs"><see cref="Environment.TickCount64"/> at the notification.</param>
/// <param name="LastCtrlCTickMs">
/// Tick of the last <b>real</b> Ctrl+C chord, or 0 when none was seen. Injected
/// keys never reach this value.
/// </param>
/// <param name="LastCtrlXTickMs">Same, for Ctrl+X.</param>
/// <param name="HookAvailable">
/// True when the low-level keyboard hook is installed. False means the process
/// cannot know whether the user pressed Ctrl+C, and Strict must answer "no".
/// </param>
/// <param name="ForegroundOwnsClipboard">
/// True when the process that owns the clipboard is the foreground process.
/// </param>
/// <param name="LastClickTickMs">
/// Tick of the last real, <b>plain</b> left click (no drag, not part of a
/// double/triple click - those are text selection, not a copy), or 0 when none
/// was seen. It is the evidence for copies made with the mouse: a context-menu
/// "Copy", a toolbar button, a web page's copy button.
/// </param>
/// <param name="LastPasteTickMs">
/// Tick of the last real Ctrl+V / Shift+Insert, or 0. A paste can make some
/// programs rewrite the clipboard; that rewrite must not read as a copy click.
/// </param>
public readonly record struct CopyIntentObservation(
    long NowTickMs,
    long LastCtrlCTickMs,
    long LastCtrlXTickMs,
    bool HookAvailable,
    bool ForegroundOwnsClipboard,
    long LastClickTickMs = 0,
    long LastPasteTickMs = 0);

/// <summary>
/// Decides whether a clipboard change was caused by the user asking for a copy.
/// </summary>
/// <remarks>
/// <para>
/// Pure: no clock, no Win32, no settings. The caller samples an
/// <see cref="CopyIntentObservation"/> and this type answers from it, so the
/// rules can be tested at their boundaries (0, 499, 500, 501 ms) without a
/// keyboard.
/// </para>
/// <para>
/// The failure that matters is a halo for a clipboard change the user did not
/// cause - Chromium rewriting the clipboard on selection, a paste round-trip,
/// a background tool. So the default (<see cref="CopyIntentMode.Strict"/>) is
/// deliberately conservative: with no hook there is no evidence, and no
/// evidence means no intent. The cost of a missed celebration is one quiet
/// copy; the cost of a false one is the defect the owner reported.
/// </para>
/// </remarks>
public static class CopyIntentPolicy
{
    /// <summary>How long after a chord a clipboard change still counts as that chord.</summary>
    public const int IntentWindowMs = 500;

    /// <summary>
    /// How long after a plain click a foreground-owned clipboard change still
    /// counts as that click's copy. Longer than a chord because a menu or web
    /// copy handler can run a frame or two after the release.
    /// </summary>
    public const int ClickWindowMs = 700;

    /// <summary>Stable token for <see cref="CopyIntentMode.Strict"/> in config.json.</summary>
    public const string StrictText = "strict";

    /// <summary>Stable token for <see cref="CopyIntentMode.Loose"/> in config.json.</summary>
    public const string LooseText = "loose";

    /// <summary>
    /// True when the observation counts as an intended copy under
    /// <paramref name="mode"/>.
    /// </summary>
    public static bool HasIntent(CopyIntentMode mode, in CopyIntentObservation observation)
    {
        var strict = StrictHasIntent(observation);

        // Anything that is not exactly Loose behaves as Strict, so a corrupt
        // enum value can never widen the gate.
        return mode == CopyIntentMode.Loose
            ? strict || observation.ForegroundOwnsClipboard
            : strict;
    }

    /// <summary>
    /// A stable, loggable reason token for the decision. Never contains
    /// clipboard content.
    /// </summary>
    public static string Describe(CopyIntentMode mode, in CopyIntentObservation observation)
    {
        var chordC = observation.HookAvailable && WithinWindow(observation, observation.LastCtrlCTickMs);
        var chordX = observation.HookAvailable && WithinWindow(observation, observation.LastCtrlXTickMs);
        if (chordC || chordX)
        {
            // Report the chord that actually matched, so a log reader can tell
            // a Ctrl+C from a Ctrl+X without guessing. When both are inside the
            // window, the freshest one caused this copy.
            var ageC = AgeMs(observation, observation.LastCtrlCTickMs);
            var ageX = AgeMs(observation, observation.LastCtrlXTickMs);
            var validC = ageC >= 0 && ageC <= IntentWindowMs;
            var validX = ageX >= 0 && ageX <= IntentWindowMs;

            return validC && (!validX || ageC <= ageX) ? "ctrl-c" : "ctrl-x";
        }

        if (ClickHasIntent(observation))
        {
            return "mouse-click";
        }

        if (mode == CopyIntentMode.Loose && observation.ForegroundOwnsClipboard)
        {
            return "loose:foreground-owns";
        }

        return observation.HookAvailable
            ? "no-intent:window-expired"
            : "no-intent:hook-unavailable";
    }

    /// <summary>
    /// Age in milliseconds of the freshest chord inside the window, or -1 when
    /// neither chord qualifies. Used only for the log line.
    /// </summary>
    public static long AgeMs(in CopyIntentObservation observation)
    {
        var fromC = AgeMs(observation, observation.LastCtrlCTickMs);
        var fromX = AgeMs(observation, observation.LastCtrlXTickMs);

        var validC = fromC >= 0 && fromC <= IntentWindowMs;
        var validX = fromX >= 0 && fromX <= IntentWindowMs;

        var chordAge = (validC, validX) switch
        {
            (true, true) => Math.Min(fromC, fromX),
            (true, false) => fromC,
            (false, true) => fromX,
            _ => -1L,
        };

        if (chordAge >= 0)
        {
            return chordAge;
        }

        return ClickHasIntent(observation) ? AgeMs(observation, observation.LastClickTickMs) : -1;
    }

    /// <summary>
    /// Parses the config token. An unknown or missing value is
    /// <see cref="CopyIntentMode.Strict"/>, never Loose: a hand-edited typo may
    /// not silently widen the gate.
    /// </summary>
    public static CopyIntentMode ParseMode(string? text)
        => string.Equals(text, LooseText, StringComparison.OrdinalIgnoreCase)
            ? CopyIntentMode.Loose
            : CopyIntentMode.Strict;

    /// <summary>The canonical config token for <paramref name="mode"/>.</summary>
    public static string FormatMode(CopyIntentMode mode)
        => mode == CopyIntentMode.Loose ? LooseText : StrictText;

    private static bool StrictHasIntent(in CopyIntentObservation observation)
        => observation.HookAvailable
            && (WithinWindow(observation, observation.LastCtrlCTickMs)
                || WithinWindow(observation, observation.LastCtrlXTickMs)
                || ClickHasIntent(observation));

    /// <summary>
    /// A mouse-made copy: a plain click inside <see cref="ClickWindowMs"/>, in the
    /// same process that then wrote the clipboard, with no paste in the way.
    /// All three are needed. The click alone is everywhere; the writer being the
    /// foreground process rules out background tools; and the paste check keeps a
    /// paste round-trip from being read as a copy.
    /// </summary>
    private static bool ClickHasIntent(in CopyIntentObservation observation)
    {
        if (!observation.HookAvailable || !observation.ForegroundOwnsClipboard)
        {
            return false;
        }

        var clickAge = AgeMs(observation, observation.LastClickTickMs);
        if (clickAge < 0 || clickAge > ClickWindowMs)
        {
            return false;
        }

        return !WithinWindow(observation, observation.LastPasteTickMs);
    }

    private static bool WithinWindow(in CopyIntentObservation observation, long chordTickMs)
    {
        var age = AgeMs(observation, chordTickMs);
        return age >= 0 && age <= IntentWindowMs;
    }

    private static long AgeMs(in CopyIntentObservation observation, long chordTickMs)
    {
        // A tick of 0 means "never seen". A negative age would mean the chord
        // happened after the notification, which a monotonic clock cannot
        // produce; treating it as absent keeps a bad sample from widening the
        // gate.
        if (chordTickMs <= 0 || chordTickMs > observation.NowTickMs)
        {
            return -1;
        }

        return observation.NowTickMs - chordTickMs;
    }
}
