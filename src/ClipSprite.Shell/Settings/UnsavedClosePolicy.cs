namespace ClipSprite.Shell.Settings;

/// <summary>What closing the settings window should do.</summary>
public enum UnsavedCloseAction
{
    /// <summary>Close (or hide/exit) without a prompt.</summary>
    CloseWithoutPrompt = 0,

    /// <summary>Ask to save first; the default answer.</summary>
    SaveAndClose = 1,

    /// <summary>Ask, and the only possible outcome is discarding.</summary>
    DiscardAndClose = 2,

    /// <summary>Ask; the user can still cancel and keep editing.</summary>
    Cancel = 3,
}

/// <summary>
/// Decides whether a close request needs the unsaved-changes dialog.
/// </summary>
/// <remarks>
/// A Windows session ending is the one case that must never show a modal
/// dialog: the machine is waiting for us, and a prompt can hold the shutdown
/// (or be invisible behind the lock screen). Unsaved settings are therefore
/// dropped in that case, which is the lesser loss.
/// </remarks>
public static class UnsavedClosePolicy
{
    /// <summary>Applies the four-row rule from task M2-4B §4.1.</summary>
    public static UnsavedCloseAction Decide(bool isDirty, bool isSystemSessionEnding, bool canSave)
    {
        if (!isDirty)
        {
            return UnsavedCloseAction.CloseWithoutPrompt;
        }

        if (isSystemSessionEnding)
        {
            return UnsavedCloseAction.CloseWithoutPrompt;
        }

        return canSave
            ? UnsavedCloseAction.SaveAndClose
            : UnsavedCloseAction.DiscardAndClose;
    }
}
