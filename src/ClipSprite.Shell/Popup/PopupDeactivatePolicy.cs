namespace ClipSprite.Shell.Popup;

/// <summary>What the popup should do when it loses activation.</summary>
public enum PopupDeactivateAction
{
    /// <summary>The deactivation came from a click on our own tray icon; stay open.</summary>
    Ignore,

    /// <summary>Pinned: stay open, and do not take activation back (§7.3).</summary>
    StayOpen,

    /// <summary>Ordinary popup: hide.</summary>
    Hide,
}

/// <summary>
/// The decision behind the history popup's close-on-deactivate behaviour
/// (task book §7.3).
/// </summary>
/// <remarks>
/// Kept out of the window so the rule can be asserted without a desktop: the
/// window only supplies the three inputs and performs the action.
///
/// The pinned case returning <see cref="PopupDeactivateAction.StayOpen"/> rather
/// than re-activating is what makes "type in Notepad and the characters go to
/// Notepad" true: the popup surrenders activation and never asks for it back.
/// </remarks>
public static class PopupDeactivatePolicy
{
    /// <summary>How long after a tray click a deactivation is attributed to that click.</summary>
    public static readonly TimeSpan TrayClickGrace = TimeSpan.FromMilliseconds(400);

    /// <summary>Decides what to do when the popup deactivates.</summary>
    /// <param name="sinceLastTrayClick">Time since the tray icon was last clicked.</param>
    /// <param name="isPinned">Whether the user pinned the popup.</param>
    /// <returns>The action the window should take.</returns>
    public static PopupDeactivateAction Decide(TimeSpan sinceLastTrayClick, bool isPinned)
    {
        if (sinceLastTrayClick < TrayClickGrace)
        {
            return PopupDeactivateAction.Ignore;
        }

        return isPinned ? PopupDeactivateAction.StayOpen : PopupDeactivateAction.Hide;
    }

    /// <summary>Whether the popup stays on screen for this action.</summary>
    public static bool StaysOpen(PopupDeactivateAction action) =>
        action is PopupDeactivateAction.Ignore or PopupDeactivateAction.StayOpen;
}
