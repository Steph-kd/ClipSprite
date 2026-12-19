namespace ClipSprite.Shell.App;

using ClipSprite.Shell.Settings;

/// <summary>Decides what one window-close request does (ADR-0009 §2.4).</summary>
public static class CloseBehaviorPolicy
{
    /// <summary>
    /// The close matrix: user close follows the setting; a system session end
    /// always exits and is never intercepted.
    /// </summary>
    public static CloseAction Decide(CloseBehavior setting, bool isSystemSessionEnding)
    {
        if (isSystemSessionEnding)
        {
            return CloseAction.Exit;
        }

        return setting == CloseBehavior.Exit ? CloseAction.Exit : CloseAction.Hide;
    }
}
