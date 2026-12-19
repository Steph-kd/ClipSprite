namespace ClipSprite.Shell.Settings;

/// <summary>
/// Decides whether a start-up should announce itself (task M2-4F S7): one
/// balloon and one brief tray highlight per process, only when the setting is
/// on and this is a real start (not a diagnostic).
/// </summary>
public static class StartupAnnouncementPolicy
{
    /// <summary>
    /// True when the announcement should fire. <paramref name="alreadyAnnounced"/>
    /// makes it once-per-process even if called twice.
    /// </summary>
    public static bool ShouldAnnounce(bool startupAnnouncement, bool isDiagnostic, bool alreadyAnnounced)
        => startupAnnouncement && !isDiagnostic && !alreadyAnnounced;

    /// <summary>Balloon title (task book §4.7).</summary>
    public const string Title = "ClipSprite 已启动";

    /// <summary>Balloon body (task book §4.7).</summary>
    public const string Body = "右键托盘图标可打开设置；左键打开历史。";

    /// <summary>How long the tray icon stays highlighted.</summary>
    public const int HighlightMs = 250;
}
