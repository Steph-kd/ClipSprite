namespace ClipSprite.Shell.Tray;

/// <summary>One tray icon and its native context menu.</summary>
public interface ITrayIcon : IDisposable
{
    /// <summary>Adds the icon; throws when Windows refuses it.</summary>
    void Show();

    /// <summary>Removes the icon without releasing the object.</summary>
    void Hide();

    /// <summary>Replaces the tooltip (max 127 characters).</summary>
    void SetTooltip(string text);

    /// <summary>Left mouse button released over the icon.</summary>
    event EventHandler? LeftClick;

    /// <summary>Menu item "退出".</summary>
    event EventHandler? ExitRequested;

    /// <summary>Menu item "设置…".</summary>
    event EventHandler? SettingsRequested;

    /// <summary>Menu item "暂停捕获"; the argument is the new pause state.</summary>
    event EventHandler<bool>? PauseToggled;

    /// <summary>Menu item "开机启动"; the argument is the new enabled state.</summary>
    event EventHandler<bool>? StartupToggled;

    /// <summary>
    /// Menu item 「重启 ClipSprite」 (task M2-4H, H-10): always present, right
    /// above 退出. It used to appear only in the stalled-UI warning state.
    /// </summary>
    event EventHandler? RestartRequested;

    /// <summary>
    /// Puts the icon into the warning state (task M2-4C, P0-D2): tooltip says
    /// the UI thread is unresponsive, the given balloon shows once, and the
    /// menu gains the restart item.
    /// </summary>
    void EnterWarningState(string balloonText);

    /// <summary>Leaves the warning state and restores the normal tooltip.</summary>
    void ExitWarningState();
}

/// <summary>
/// A tray that can show a neutral info balloon (task M2-4D §3): icon, tooltip
/// and menu untouched, one NIF_INFO balloon.
/// </summary>
public interface IInfoBalloonTray
{
    /// <summary>Shows one info balloon with the given title and text.</summary>
    void ShowInfoBalloon(string title, string text);
}
