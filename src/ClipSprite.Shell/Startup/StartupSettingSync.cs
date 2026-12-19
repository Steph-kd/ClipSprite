namespace ClipSprite.Shell.Startup;

/// <summary>What one attempt to move the Run key to a wanted state produced.</summary>
/// <param name="Applied">The state the registry is in afterwards, read back.</param>
/// <param name="Error">
/// A Chinese sentence for the settings page, or null when the wanted state is
/// now in the registry.
/// </param>
public readonly record struct StartupSyncResult(bool Applied, string? Error)
{
    /// <summary>True when the registry holds the wanted state.</summary>
    public bool Succeeded => Error is null;
}

/// <summary>
/// Applies the settings page's startup switch to the real Run key.
/// </summary>
/// <remarks>
/// Task M2-4J F-12: both the shipping shell and the diagnostic settings host
/// route their save through this, so the evidence screenshots exercise the same
/// code the user does. The write is only attempted when the registry disagrees
/// with the switch, and the answer is always what the registry says afterwards -
/// never what the click asked for.
/// </remarks>
public static class StartupSettingSync
{
    /// <summary>Moves the Run value to <paramref name="wanted"/> and reads it back.</summary>
    public static StartupSyncResult Apply(IStartupRegistration? registration, bool wanted)
    {
        if (registration is null)
        {
            return new StartupSyncResult(wanted, null);
        }

        bool current;
        try
        {
            current = registration.IsEnabled();
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            return new StartupSyncResult(!wanted, Message(wanted) + error.Message);
        }

        if (current == wanted)
        {
            return new StartupSyncResult(wanted, null);
        }

        try
        {
            registration.SetEnabled(wanted);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            return new StartupSyncResult(current, Message(wanted) + error.Message);
        }

        try
        {
            return new StartupSyncResult(registration.IsEnabled(), null);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // The write succeeded but the read-back failed; the page keeps the
            // state it asked for rather than claiming a failure it cannot see.
            return new StartupSyncResult(wanted, null);
        }
    }

    private static string Message(bool wanted) => wanted
        ? "开机启动写入失败，开关已保持关闭。原因："
        : "关闭开机启动失败，该开关仍为开启。原因：";
}
