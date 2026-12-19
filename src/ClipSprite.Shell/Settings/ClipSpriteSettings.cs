namespace ClipSprite.Shell.Settings;

/// <summary>
/// The persisted user settings. Stored as one readable JSON document next to
/// the history database; every field is optional when reading, so a file
/// written by an older build still loads.
/// </summary>
public sealed record ClipSpriteSettings(
    int SchemaVersion,
    FeedbackSettings Feedback,
    HistorySettings History,
    CaptureSettings Capture,
    AppSettings App,
    DiagnosticsSettings Diagnostics,
    SupervisorSettings Supervisor);

/// <summary>
/// Everything the feedback layer reads: which parts are on, what they look
/// like, and how long the animation runs.
/// </summary>
/// <param name="HaloEnabled">Draw the halo around the located target.</param>
/// <param name="SpriteEnabled">Draw the sprite.</param>
/// <param name="HaloColorArgb">
/// Halo stroke colour as 0xAARRGGBB. The alpha channel is where the halo's
/// transparency lives, which is why there is no separate opacity field.
/// </param>
/// <param name="HaloThicknessPx">
/// How far the halo extends beyond the target, in physical pixels. Also the
/// overlay window's inflation, so the glow always has room inside it.
/// </param>
/// <param name="SpriteId">Catalog id of the chosen sprite; falls back to the built-in default.</param>
/// <param name="SpriteTargetHeightPx">
/// Sprite height in physical pixels when content-relative sizing is off
/// (ADR-0004 allows 32-256).
/// </param>
/// <param name="SpriteOpacity">Sprite opacity, 0-1.</param>
/// <param name="TotalDurationMs">
/// Total time on screen. Every preset scales its stages to this, so the
/// animation is duration-invariant (600-4000).
/// </param>
/// <param name="MotionPresetId">Motion preset id; <c>soft-focus</c> is the default.</param>
/// <param name="ReduceMotion">Honour the system's "reduce motion" preference.</param>
/// <param name="HaloLinkedToSprite">
/// True (the default) means the halo runs for 80% of <paramref name="TotalDurationMs"/>
/// and therefore follows it; false lets the halo be timed on its own.
/// </param>
/// <param name="HaloColorHistory">
/// The recently used halo colours as a <c>|</c>-separated <c>#RRGGBB</c> list,
/// newest first. A string rather than an array: this record is compared by
/// value, and an array field would compare by reference, so two settings
/// objects that look identical would no longer be equal. An empty string is
/// the normal state (first run, or a file written before this field existed).
/// </param>
/// <param name="HaloPalette">
/// The five fixed halo slots, <c>|</c>-separated. Positional: slot 3 is always
/// the third dot on screen, whatever was used last. Empty or missing segments
/// are unassigned slots, not defaults; a settings file with no field at all
/// starts on <see cref="SettingsDefaults.DefaultHaloPalette"/>.
/// </param>
/// <param name="HaloStyleId">Halo style: <c>soft</c> (default), <c>inner</c> or <c>solid</c>.</param>
/// <param name="HaloSpreadPx">Soft falloff width in physical pixels (0-32).</param>
/// <param name="HaloIntensityPercent">Soft peak strength (10-100).</param>
/// <param name="HaloGradientMode">Second colour source: <c>auto</c> (default) or <c>manual</c>.</param>
/// <param name="HaloGradientColor2Argb">The manual second colour; ignored while the mode is auto.</param>
/// <param name="HaloGradientOuterLight">True puts the brighter end of the ramp at the outer edge.</param>
/// <param name="HaloAnchor">Halo scope: <c>selection</c> (default) or <c>window</c>.</param>
/// <param name="HaloEdges">
/// Window-mode edges: <c>all</c> (default) or a comma combination of
/// <c>top</c>, <c>bottom</c>, <c>left</c> and <c>right</c>.
/// </param>
/// <param name="HaloWindowDepthPx">
/// Window-mode band depth in physical pixels (4-48). No longer shown on the
/// settings page; derived from <paramref name="HaloThicknessPx"/> when written.
/// </param>
/// <param name="SpriteDirection">
/// Where the sprite sits relative to the text: <c>down</c> (default), <c>up</c>,
/// <c>left</c> or <c>right</c>. The solver degrades in a fixed order when the
/// preferred side has no room on screen.
/// </param>
/// <param name="SpriteGapPx">
/// Distance between the text and the sprite's near edge, in physical pixels
/// (0-40, default 12).
/// </param>
public sealed record FeedbackSettings(
    bool HaloEnabled = true,
    bool SpriteEnabled = true,
    uint HaloColorArgb = SettingsDefaults.DefaultHaloColorArgb,
    int HaloThicknessPx = SettingsDefaults.DefaultHaloThicknessPx,
    string SpriteId = SettingsDefaults.DefaultSpriteId,
    int SpriteTargetHeightPx = SettingsDefaults.DefaultSpriteTargetHeightPx,
    double SpriteOpacity = SettingsDefaults.DefaultSpriteOpacity,
    int TotalDurationMs = SettingsDefaults.DefaultTotalDurationMs,
    string MotionPresetId = SettingsDefaults.DefaultMotionPresetId,
    bool ReduceMotion = false,
    bool HaloLinkedToSprite = true,
    string HaloColorHistory = "",
    string HaloPalette = SettingsDefaults.DefaultHaloPalette,
    string HaloStyleId = SettingsDefaults.DefaultHaloStyleId,
    int HaloSpreadPx = SettingsDefaults.DefaultHaloSpreadPx,
    int HaloIntensityPercent = SettingsDefaults.DefaultHaloIntensityPercent,
    string HaloGradientMode = SettingsDefaults.DefaultHaloGradientMode,
    uint HaloGradientColor2Argb = SettingsDefaults.DefaultHaloGradientColor2Argb,
    bool HaloGradientOuterLight = true,
    string HaloAnchor = SettingsDefaults.DefaultHaloAnchor,
    string HaloEdges = SettingsDefaults.DefaultHaloEdges,
    int HaloWindowDepthPx = SettingsDefaults.DefaultHaloWindowDepthPx,
    string SpriteDirection = SettingsDefaults.DefaultSpriteDirection,
    int SpriteGapPx = SettingsDefaults.DefaultSpriteGapPx,
    string SpriteAnchor = SettingsDefaults.DefaultSpriteAnchor);

/// <summary>History window shape, retention and disk budget.</summary>
/// <param name="RetentionCount">Rows kept; one of <see cref="SettingsDefaults.RetentionChoices"/>.</param>
/// <param name="PreviewLines">Preview lines per row (1-3), which also picks the row height.</param>
/// <param name="PreviewCharsPerLine">Characters per preview line (40-300).</param>
/// <param name="DiskQuotaMb">
/// Total history budget in MiB (100-4096). Older settings files do not carry
/// it, so it defaults rather than failing to load.
/// </param>
/// <param name="MaxItemMb">Largest single item in MiB (1-100); larger copies are skipped.</param>
/// <param name="PopupPositionSaved">
/// True once the user has dragged the history popup somewhere; from then on the
/// popup opens there instead of following the cursor (§2.6 R6).
/// </param>
/// <param name="PopupLeftPx">Saved left edge in physical pixels; negative is legal on a left-hand monitor.</param>
/// <param name="PopupTopPx">Saved top edge in physical pixels.</param>
/// <param name="DetailFontSize">
/// Font size of the history detail pane, in DIP (task M2-4H H-8): one of
/// <see cref="SettingsDefaults.DetailFontSizes"/>, default 13. It changes the
/// detail text only - never the row font or the row height - and is offered on
/// the settings history page alone, never inside the popup.
/// </param>
public sealed record HistorySettings(
    int RetentionCount,
    int PreviewLines,
    int PreviewCharsPerLine,
    int DiskQuotaMb = SettingsDefaults.DefaultDiskQuotaMb,
    int MaxItemMb = SettingsDefaults.DefaultMaxItemMb,
    bool PopupPositionSaved = false,
    int PopupLeftPx = 0,
    int PopupTopPx = 0,
    int DetailFontSize = SettingsDefaults.DefaultDetailFontSize);

/// <summary>Capture switches.</summary>
/// <param name="Paused">Capture is paused; the clipboard is still observed.</param>
/// <param name="StrictMode">The M1-era strict switch, kept for schema compatibility.</param>
/// <param name="IntentMode">
/// Which evidence counts as "the user asked for this copy" -
/// <c>strict</c> (default: a real Ctrl+C/X within 500 ms) or <c>loose</c>
/// (strict, plus a foreground-owned copy). Stored as a token, not a bool, so a
/// third mode can be added without another schema bump. See
/// <see cref="ClipSprite.Core.Clipboard.CopyIntentPolicy"/>.
/// </param>
public sealed record CaptureSettings(
    bool Paused,
    bool StrictMode,
    string IntentMode = ClipSprite.Core.Clipboard.CopyIntentPolicy.StrictText,
    bool PrivacyProtectionEnabled = true);

/// <summary>
/// Diagnostics data retention (task M2-4D §4.5): whether automatic cleanup
/// runs and how old / how many dumps and logs it keeps.
/// </summary>
public sealed record DiagnosticsSettings(
    bool RetentionEnabled = true,
    int DumpMaxAgeDays = 7,
    int DumpMaxCount = 10,
    int LogMaxAgeDays = 14,
    int LogMaxCount = 30);

/// <summary>Window-close behaviour, startup registration and the accent theme.</summary>
/// <param name="AccentColor">
/// The chosen accent as <c>#RRGGBB</c>. It lives in <c>app</c> because it is a
/// piece of application appearance, not a capture or history rule; the six
/// presets are defined by <see cref="AccentPalette"/>.
/// </param>
/// <param name="AccentSlots">
/// The six editable accent slots as <c>#RRGGBB</c> joined with <c>|</c>, in
/// display order (task M2-4I K-4). Editing a slot's pencil replaces one entry;
/// the presets in <see cref="AccentPalette"/> are only ever the defaults.
/// </param>
/// <param name="AccentSlotIndex">
/// Which slot the applied accent came from, 0..5; -1 means a custom colour from
/// the colour wheel that belongs to no slot.
/// </param>
/// <param name="HotKey">
/// Global hot-key combination that opens the history popup, e.g. "Win+Alt+V".
/// Empty disables registration (task M2-4F S3).
/// </param>
/// <param name="StartupAnnouncement">
/// Whether the one-time startup balloon and tray highlight are shown
/// (task M2-4F S7).
/// </param>
public sealed record AppSettings(
    CloseBehavior CloseBehavior,
    bool RunAtStartup,
    string AccentColor = SettingsDefaults.DefaultAccentColor,
    string AccentSlots = SettingsDefaults.DefaultAccentSlots,
    int AccentSlotIndex = SettingsDefaults.DefaultAccentSlotIndex,
    string HotKey = SettingsDefaults.DefaultHotKey,
    bool StartupAnnouncement = SettingsDefaults.DefaultStartupAnnouncement,
    string ThemeStyle = SettingsDefaults.DefaultThemeStyle,
    string ThemeMode = SettingsDefaults.DefaultThemeMode);

/// <summary>
/// The out-of-process supervisor's switches (task M2-4H, H-2/H-10).
/// </summary>
/// <param name="AutoRestart">
/// True (the default) means a frozen UI is killed and relaunched. False keeps
/// the detection - a <c>stall-*.txt</c> and a <c>supervisor-detected-*.txt</c>
/// are still written - but never kills the process.
/// </param>
public sealed record SupervisorSettings(bool AutoRestart = true);

/// <summary>What the window close button does.</summary>
public enum CloseBehavior
{
    MinimizeToTray = 0,
    Exit = 1,
}

/// <summary>The action chosen for one close request.</summary>
public enum CloseAction
{
    Hide = 0,
    Exit = 1,
}

/// <summary>The product defaults from the task book and ADR-0009.</summary>
public static class SettingsDefaults
{
    /// <summary>The schema version this build writes.</summary>
    /// <remarks>
    /// 8 since task M2-4I K-4. Version 3 was M2-3-R2's feedback baseline;
    /// version 4 adds the persisted accent colour; version 5 adds the
    /// diagnostics retention block; version 6 adds the global hot key and the
    /// startup announcement flag; version 7 adds the supervisor block
    /// (<c>supervisor.autoRestart</c>) and <c>history.detailFontSize</c>;
    /// version 8 adds the six editable accent slots
    /// (<c>app.accentSlots</c>, <c>app.accentSlotIndex</c>); version 9 widens
    /// the sprite gap to 0-200 px on a 1.3-power curve (task M2-4J F-10). The loader is
    /// additive: v1-v7 files read with every missing key filled from the
    /// defaults and every present value left untouched - a v7 file's accent
    /// slot index is recovered by looking its accent colour up in the default
    /// slots, and -1 when there is no match.
    /// </remarks>
    public const int CurrentSchemaVersion = 9;

    /// <summary>The six detail-pane font sizes offered on the history page (H-8).</summary>
    public static readonly int[] DetailFontSizes = [12, 13, 15, 16, 19, 20];

    /// <summary>Default detail-pane font size, in DIP.</summary>
    public const int DefaultDetailFontSize = 13;

    /// <summary>The accent colour a fresh profile uses (Scheme C glacier blue).</summary>
    public const string DefaultAccentColor = "#4FA9EB";

    /// <summary>The six editable accent slots a fresh profile starts with (slots 1–4 match the four themes).</summary>
    public const string DefaultAccentSlots = "#4FA9EB|#F05A22|#19B394|#FF2E97|#00C2DB|#8470FF";

    /// <summary>
    /// The slot a fresh profile's accent comes from: slot 0, which holds the
    /// default colour.
    /// </summary>
    public const int DefaultAccentSlotIndex = 0;

    /// <summary>Default global hot-key: Win+Alt+V opens the history popup (S3).</summary>
    public const string DefaultHotKey = "Win+Alt+V";

    /// <summary>Default startup announcement (balloon + tray highlight) on (S7).</summary>
    public const bool DefaultStartupAnnouncement = true;

    /// <summary>Default visual theme family: mica / mecha / pop / cyber.</summary>
    public const string DefaultThemeStyle = "mica";

    /// <summary>Default light/dark appearance mode: light / dark.</summary>
    public const string DefaultThemeMode = "light";

    /// <summary>Default disk budget for history, in MiB.</summary>
    public const int DefaultDiskQuotaMb = 1024;

    /// <summary>Smallest disk budget the settings accept, in MiB.</summary>
    public const int MinDiskQuotaMb = 100;

    /// <summary>Largest disk budget the settings accept, in MiB.</summary>
    public const int MaxDiskQuotaMb = 4096;

    /// <summary>Default per-item cap, in MiB.</summary>
    public const int DefaultMaxItemMb = 50;

    /// <summary>Smallest per-item cap the settings accept, in MiB.</summary>
    public const int MinMaxItemMb = 1;

    /// <summary>Largest per-item cap the settings accept, in MiB.</summary>
    public const int MaxMaxItemMb = 100;

    /// <summary>Allowed retention counts; the nearest one wins.</summary>
    public static readonly int[] RetentionChoices = [10, 20, 50, 100];

    // --- Feedback defaults (task book 5.6) --------------------------------

    /// <summary>The halo colour the settings page starts on (#8470FF).</summary>
    public const uint DefaultHaloColorArgb = 0xFF8470FF;

    /// <summary>
    /// Default halo band thickness, in physical pixels. It is also the
    /// thickness PROJECT_PLAN 5.6 asks for, so
    /// <see cref="OverlayPlacement.DefaultHaloThicknessPx"/> and the settings
    /// default are the same number. Task M2-4J F-11 shortened the range to
    /// 2-42 px without moving this default.
    /// </summary>
    public const int DefaultHaloThicknessPx = 24;

    /// <summary>Default sprite: the first built-in Emoji (see SpriteCatalog).</summary>
    public const string DefaultSpriteId = "emoji-2705";

    /// <summary>Default sprite height for the fixed-size mode (ADR-0004).</summary>
    public const int DefaultSpriteTargetHeightPx = 76;

    /// <summary>Default sprite opacity.</summary>
    public const double DefaultSpriteOpacity = 1.0;

    /// <summary>Default total time on screen, in milliseconds.</summary>
    public const int DefaultTotalDurationMs = 1200;

    /// <summary>Default motion preset: the soft focus reveal.</summary>
    public const string DefaultMotionPresetId = "soft-focus";

    // --- Feedback clamps ---------------------------------------------------

    /// <summary>Shortest total duration the settings accept.</summary>
    public const int MinTotalDurationMs = 600;

    /// <summary>Longest total duration the settings accept.</summary>
    public const int MaxTotalDurationMs = 4000;

    /// <summary>Smallest sprite height the settings accept (task M2-4K: 2 px at 0 %).</summary>
    public const int MinSpriteTargetHeightPx = 2;

    /// <summary>
    /// Largest sprite height the settings accept (reduced 30% from 480 px to 336 px).
    /// </summary>
    public const int MaxSpriteTargetHeightPx = 336;

    /// <summary>Widest halo the settings accept (task M2-4J F-11: 100 % of 2-42 px).</summary>
    public const int MaxHaloThicknessPx = 42;

    /// <summary>Narrowest halo band the settings accept.</summary>
    public const int MinHaloThicknessPx = 2;

    /// <summary>The halo style a fresh install uses: the soft falloff.</summary>
    public const string DefaultHaloStyleId = "soft";

    /// <summary>The style ids the settings accept, in display order.</summary>
    public static readonly string[] HaloStyleIds = ["soft", "inner", "solid"];

    /// <summary>Default width of the soft falloff, in physical pixels.</summary>
    public const int DefaultHaloSpreadPx = 24;

    /// <summary>Widest soft falloff the settings accept (task M2-4J F-11: 100 % of 2-62 px).</summary>
    public const int MaxHaloSpreadPx = 62;

    /// <summary>Narrowest soft falloff the settings accept (task M2-4H H-5: 0 %).</summary>
    public const int MinHaloSpreadPx = 2;

    /// <summary>Default soft peak strength.</summary>
    public const int DefaultHaloIntensityPercent = 55;

    /// <summary>Weakest soft peak the settings accept (task M2-4H H-5: 0 %).</summary>
    public const int MinHaloIntensityPercent = 0;

    /// <summary>Strongest soft peak the settings accept.</summary>
    public const int MaxHaloIntensityPercent = 100;

    /// <summary>The gradient mode a fresh install uses.</summary>
    public const string DefaultHaloGradientMode = "auto";

    /// <summary>The gradient modes the settings accept, in display order.</summary>
    public static readonly string[] HaloGradientModes = ["auto", "manual"];

    /// <summary>The manual second colour before the user picks one.</summary>
    public const uint DefaultHaloGradientColor2Argb = 0; // 0 = "same as the halo colour"

    /// <summary>Fraction of the total duration the halo runs for when linked.</summary>
    public const double HaloLinkedDurationFraction = 0.8;

    /// <summary>The default five-slot palette written on a fresh install.</summary>
    public const string DefaultHaloPalette =
        "#8470FF|#FFD166|#06D6A0|#118AB2|#EF476F";

    /// <summary>The halo scope a fresh install uses.</summary>
    public const string DefaultHaloAnchor = "selection";

    /// <summary>The halo scopes the settings accept.</summary>
    public static readonly string[] HaloAnchorModes = ["selection", "window"];

    /// <summary>The window edge set a fresh install uses.</summary>
    public const string DefaultHaloEdges = "all";

    /// <summary>
    /// Default window band depth in physical pixels. Kept equal to
    /// <see cref="DefaultHaloThicknessPx"/>: task M2-3 §2.4 removed the separate
    /// depth control and the window halo's band is the halo thickness.
    /// </summary>
    public const int DefaultHaloWindowDepthPx = DefaultHaloThicknessPx;

    /// <summary>Shallowest window band the settings accept (the thickness floor).</summary>
    public const int MinHaloWindowDepthPx = MinHaloThicknessPx;

    /// <summary>Deepest window band the settings accept (the thickness ceiling).</summary>
    public const int MaxHaloWindowDepthPx = MaxHaloThicknessPx;

    /// <summary>The direction a fresh install puts the sprite in.</summary>
    public const string DefaultSpriteDirection = "down";

    /// <summary>Default sprite popup anchor: "selection" (selected text) or "cursor" (mouse pointer).</summary>
    public const string DefaultSpriteAnchor = "selection";

    /// <summary>Distance between the text and the sprite's near edge, in pixels.</summary>
    public const int DefaultSpriteGapPx = 12;

    /// <summary>Closest the sprite may come to the text.</summary>
    public const int MinSpriteGapPx = 0;

    /// <summary>Furthest the sprite may sit from the text (task M2-4J F-10: 200 px).</summary>
    public const int MaxSpriteGapPx = 200;

    /// <summary>Default settings: 10 rows, 1 preview line, 80 characters.</summary>
    public static ClipSpriteSettings Current { get; } = new(
        CurrentSchemaVersion,
        new FeedbackSettings(HaloEnabled: true, SpriteEnabled: true),
        new HistorySettings(RetentionCount: 10, PreviewLines: 1, PreviewCharsPerLine: 80),
        new CaptureSettings(Paused: false, StrictMode: false),
        new AppSettings(CloseBehavior.MinimizeToTray, RunAtStartup: false),
        new DiagnosticsSettings(),
        new SupervisorSettings());

    // --- Diagnostics retention defaults (task M2-4D §4.5) -------------------

    /// <summary>How many days a dump may age before auto-cleanup, by default.</summary>
    public const int DefaultDiagnosticsDumpMaxAgeDays = 7;

    /// <summary>How many dumps auto-cleanup keeps at most, by default.</summary>
    public const int DefaultDiagnosticsDumpMaxCount = 10;

    /// <summary>How many days a log may age before auto-cleanup, by default.</summary>
    public const int DefaultDiagnosticsLogMaxAgeDays = 14;

    /// <summary>How many logs auto-cleanup keeps at most, by default.</summary>
    public const int DefaultDiagnosticsLogMaxCount = 30;

    /// <summary>Smallest retention age (days) the diagnostics settings accept.</summary>
    public const int MinDiagnosticsMaxAgeDays = 1;

    /// <summary>Largest retention age (days) the diagnostics settings accept.</summary>
    public const int MaxDiagnosticsMaxAgeDays = 365;

    /// <summary>Smallest retention count the diagnostics settings accept.</summary>
    public const int MinDiagnosticsMaxCount = 1;

    /// <summary>Largest retention count the diagnostics settings accept.</summary>
    public const int MaxDiagnosticsMaxCount = 200;
}
