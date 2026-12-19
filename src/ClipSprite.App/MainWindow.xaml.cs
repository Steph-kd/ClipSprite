using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Path = System.IO.Path;
using System.Windows.Threading;
using ClipSprite.App.Themes;
using ClipSprite.App.ViewModels;
using ClipSprite.App.Views;
using ClipSprite.Core.Clipboard;
using ClipSprite.Core.Colors;
using ClipSprite.Core.Diagnostics;
using ClipSprite.Core.Halo;
using ClipSprite.Core.Sprites;
using ClipSprite.Shell.Settings;
using ClipSprite.Sprites;
using ClipSprite.Sprites.Motion;
using Microsoft.Win32;

namespace ClipSprite.App;

/// <summary>
/// The settings window the tray's 设置… item opens.
/// </summary>
/// <remarks>
/// <para>
/// M2-4B changed the edit model: controls write into a <see cref="SettingsDraft"/>
/// and nothing reaches disk until the user presses 保存 or Ctrl+S. The live
/// feedback overlay is previewed from the draft after a 250 ms debounce, so a
/// slider drag shows its effect without writing config.json on every pixel.
/// </para>
/// <para>
/// The window owns the unsaved-close prompt. The shell asks it through
/// <see cref="TryCloseForExit"/> before a tray exit, so exiting the program is
/// not a way to lose a draft by accident.
/// </para>
/// </remarks>
public partial class MainWindow : Window
{
    private static readonly Dictionary<string, string> MotionLabels = new(StringComparer.OrdinalIgnoreCase)
    {
        [MotionPresets.DefaultId] = "柔焦浮现（默认）",
        ["peek-settle"] = "探头回稳",
        ["spring-pop"] = "弹性弹出",
        ["paper-reveal"] = "纸张展开",
    };

    /// <summary>Which halo styles the picker offers, in display order.</summary>
    private static readonly (string Id, string Label)[] HaloStyles =
    [
        ("soft", "柔和"),
        ("inner", "内侧"),
        ("solid", "实心"),
    ];

    private static readonly Dictionary<string, string> NavSections = new(StringComparer.OrdinalIgnoreCase)
    {
        ["halo"] = "HaloSection",
        ["sprite"] = "SpriteSection",
        ["history"] = "HistorySection",
        ["capture"] = "CaptureSection",
        ["general"] = "GeneralSection",
        ["data"] = "DataSection",
        ["about"] = "AboutSection",
    };

    private readonly List<Ellipse> _slotFills = [];
    private readonly List<Ellipse> _slotRings = [];
    private readonly List<Button> _slotPencils = [];
    private readonly uint[] _slotColors = new uint[HaloPalette.SlotCount];
    private readonly SpriteThumbnailCache _thumbnails = new();
    private readonly List<Button> _accentPencils = [];

    /// <summary>
    /// True only while a screenshot probe drives the window: the sprite row's
    /// delete button is hover-revealed in the product, and a locked desktop
    /// cannot produce a hover. See <see cref="RevealSpriteDeleteForDiagnostic"/>.
    /// </summary>
    private bool _revealSpriteDelete;
    private readonly DispatcherTimer _previewTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly DispatcherTimer _previewPlayTimer = new() { Interval = TimeSpan.FromMilliseconds(160) };

    /// <summary>
    /// How far the "边框（整窗）" row is dimmed while the halo follows the
    /// selection. Matches the demo's <c>opacity .55</c>.
    /// </summary>
    public const double DisabledRowOpacity = 0.55;

    /// <summary>The debounce before a draft is shown in the live preview.</summary>
    public static readonly TimeSpan PreviewDebounce = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// The debounce between a gesture's release and the one emergence play
    /// (task M2-4I J-1). Shorter than the drag-follow debounce so a release
    /// always wins against a pending settled redraw.
    /// </summary>
    public static readonly TimeSpan PreviewPlayDebounce = TimeSpan.FromMilliseconds(160);

    private Dictionary<string, FrameworkElement> _sections = [];
    private SettingsDraft? _draft;
    private Func<ClipSpriteSettings, string?>? _save;
    private Action? _requestClose;
    private Func<string, ImportResult>? _importSprite;
    private Func<string, string?, SpriteDeleteResult>? _deleteSprite;
    private Action? _clearHistory;
    private HistoryPopupViewModel? _historyPanel;
    private string? _dataRoot;
    private bool _loading;
    private bool _forceClose;
    private bool _recordingHotKey;

    /// <summary>
    /// The unsaved-settings prompt that is currently open, if any (task
    /// M2-4K-R2). A second request re-raises this one rather than opening a
    /// second dialog: on 2026-11-26 the Owner clicked 退出 repeatedly and eight
    /// identical prompts stacked on each other, none of them in front.
    /// </summary>
    private UnsavedChangesDialog? _openPrompt;

    /// <summary>
    /// True while <see cref="ResolveUnsavedChoice"/> is asking. Guards against
    /// a second tray click arriving re-entrantly through the modal loop.
    /// </summary>
    private bool _promptOpen;

    /// <summary>Creates the window; <see cref="Bind"/> supplies the behavior.</summary>
    public MainWindow()
    {
        InitializeComponent();

        _sections = new Dictionary<string, FrameworkElement>(StringComparer.Ordinal)
        {
            ["HaloSection"] = HaloSection,
            ["SpriteSection"] = SpriteSection,
            ["HistorySection"] = HistorySection,
            ["CaptureSection"] = CaptureSection,
            ["GeneralSection"] = GeneralSection,
            ["DataSection"] = DataSection,
            ["AboutSection"] = AboutSection,
        };

        RetentionBox.ItemsSource = SettingsDefaults.RetentionChoices;
        PreviewLinesBox.ItemsSource = new[] { 1, 2, 3 };
        QuotaBox.ItemsSource = new[] { 256, 512, 1024, 2048, 4096 };
        MaxItemBox.ItemsSource = new[] { 10, 25, 50, 100 };

        IsVisibleChanged += OnWindowIsVisibleChanged;


        // S4: WindowStyle=None gives no WS_MINIMIZEBOX, so the taskbar button
        // can only foreground the window. Add the style bit on the real HWND
        // while keeping the borderless look (do not switch to SingleBorderWindow).
        SourceInitialized += OnSourceInitialized;

        BuildHaloSlots();
        BuildAccentSwatches();
        PopulateHaloChoices();
        PopulateMotionPresets();

        _previewTimer.Tick += (_, _) =>
        {
            _previewTimer.Stop();
            PreviewNow();
        };

        _previewPlayTimer.Tick += (_, _) =>
        {
            _previewPlayTimer.Stop();
            PreviewPlayNow();
        };

        AttachPreviewReleaseHooks();

        var version = Assembly.GetExecutingAssembly().GetName().Version;
        VersionText.Text = version is null ? "1.0.0" : version.ToString(3);
        ShowSection("halo");

        ApplyHelpToolTips();
        WindowResizeGrips.Install(this, WindowRoot, new Thickness(0));
    }

    /// <summary>
    /// S6: attach the hover help to row titles and page titles only. Titles have
    /// no background, so hovering the blank area to their right (or the control
    /// itself) shows nothing; only the text does.
    /// </summary>
    private void ApplyHelpToolTips()
    {
        var rowStyle = TryFindResource("RowLabel") as Style;
        var titleStyle = TryFindResource("SectionTitle") as Style;
        var tipStyle = TryFindResource("CsHelpTip") as Style;

        foreach (var text in EnumerateTextBlocks(this))
        {
            if (rowStyle is not null && ReferenceEquals(text.Style, rowStyle))
            {
                var entry = SettingsHelpCatalog.FindByTitle(text.Text);
                if (entry is null)
                {
                    continue;
                }

                AttachHelp(text, entry.Help, tipStyle);
            }
            else if (titleStyle is not null && ReferenceEquals(text.Style, titleStyle))
            {
                if (SettingsHelpCatalog.PageNotes.TryGetValue(text.Text, out var note))
                {
                    AttachHelp(text, note, tipStyle);
                }
            }
        }
    }

    /// <summary>
    /// Attaches the help tooltip to one label. Internal so the Settings tests
    /// can assert the disabled-row behaviour without opening a window.
    /// </summary>
    internal static void AttachHelp(TextBlock text, string help, Style? tipStyle)
    {
        var tip = new ToolTip { Content = help };
        if (tipStyle is not null)
        {
            tip.Style = tipStyle;
        }

        text.ToolTip = tip;
        ToolTipService.SetInitialShowDelay(text, 350);
        ToolTipService.SetShowDuration(text, 60000);
        ToolTipService.SetBetweenShowDelay(text, 100);
        // S6-2 (task M2-4F-R2 B-04): a disabled row (e.g. 边框（整窗） in
        // selection mode) inherits IsEnabled=false from its container, and WPF
        // then suppresses the tooltip unless this is set.
        ToolTipService.SetShowOnDisabled(text, true);
        ToolTipService.SetPlacement(text, System.Windows.Controls.Primitives.PlacementMode.Bottom);
        ToolTipService.SetHorizontalOffset(text, -6);

        text.Cursor = System.Windows.Input.Cursors.Help;
        text.MouseEnter += (_, _) =>
            text.SetResourceReference(TextBlock.ForegroundProperty, "CsAccent");
        text.MouseLeave += (_, _) =>
            text.ClearValue(TextBlock.ForegroundProperty);
    }

    private static IEnumerable<TextBlock> EnumerateTextBlocks(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is TextBlock tb)
            {
                yield return tb;
            }

            if (child is DependencyObject node)
            {
                foreach (var inner in EnumerateTextBlocks(node))
                {
                    yield return inner;
                }
            }
        }
    }

    /// <summary>S4: add WS_MINIMIZEBOX to the borderless window's own HWND.</summary>
    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        const int GwlStyle = -16;
        const long WsMinimizeBox = 0x00020000L;
        if (IntPtr.Size == 8)
        {
            var style = NativeMethods64.GetWindowLongPtr64(handle, GwlStyle).ToInt64();
            if ((style & WsMinimizeBox) == 0)
            {
                _ = NativeMethods64.SetWindowLongPtr64(handle, GwlStyle, new IntPtr(style | WsMinimizeBox));
            }
        }
        else
        {
            var style = NativeMethods64.GetWindowLong32(handle, GwlStyle);
            if ((style & WsMinimizeBox) == 0)
            {
                _ = NativeMethods64.SetWindowLong32(handle, GwlStyle, (int)(style | WsMinimizeBox));
            }
        }
    }

    /// <summary>Connects the window to the shell.</summary>
    /// <param name="settings">The current persisted settings.</param>
    /// <param name="dataRoot">Where custom sprites, logs and the config live.</param>
    /// <param name="save">
    /// Persists a draft; returns null on success or a short reason on failure.
    /// </param>
    /// <param name="requestClose">Runs the app's close behavior.</param>
    /// <param name="importSprite">Copies a chosen image into the sprite library.</param>
    /// <param name="deleteSprite">
    /// Deletes a custom sprite; receives its id and the currently selected id.
    /// </param>
    /// <param name="clearHistory">Clears stored history, when the host supports it.</param>
    public void Bind(
        ClipSpriteSettings settings,
        string dataRoot,
        Func<ClipSpriteSettings, string?> save,
        Action requestClose,
        Func<string, ImportResult> importSprite,
        Func<string, string?, SpriteDeleteResult> deleteSprite,
        Action? clearHistory = null,
        HistoryPopupViewModel? historyPanel = null)
    {
        _dataRoot = dataRoot;
        _save = save;
        _requestClose = requestClose;
        _importSprite = importSprite;
        _deleteSprite = deleteSprite;
        _clearHistory = clearHistory;
        _draft = new SettingsDraft(settings);
        ClearHistoryButton.IsEnabled = _clearHistory is not null;

        // H-8: the settings page hosts the very same panel the popup does, on
        // the same view model - one query, one sort order, one list, so a
        // delete here reaches the popup (and the other way round) with no
        // extra plumbing.
        _historyPanel = historyPanel;
        HistoryPanelEmbedded.DataContext = historyPanel;
        HistoryPanelEmbedded.Visibility = historyPanel is null ? Visibility.Collapsed : Visibility.Visible;
        HistoryPanelEmbedded.DetailFontSize = settings.History.DetailFontSize;
        historyPanel?.Refresh();

        RefreshFrom(settings, force: true);
    }

    /// <summary>Shows a settings snapshot without raising change handlers.</summary>
    /// <remarks>
    /// Called when the shell changes settings outside this window (the tray's
    /// pause switch). A dirty draft is the user's work and is never overwritten.
    /// </remarks>
    public void RefreshFrom(ClipSpriteSettings settings) => RefreshFrom(settings, force: false);

    private void RefreshFrom(ClipSpriteSettings settings, bool force)
    {
        ArgumentNullException.ThrowIfNull(settings);

        if (_draft is null)
        {
            _draft = new SettingsDraft(settings);
        }
        else
        {
            _draft.SyncSaved(settings);
        }

        UpdatePaths();
        UpdateStatus();

        if (_draft.IsDirty && !force)
        {
            return;
        }

        LoadIntoControls(settings);
        PreviewNow();
    }

    /// <summary>True while the window holds edits that are not on disk.</summary>
    public bool HasUnsavedChanges => _draft?.IsDirty == true;

    /// <summary>The draft as it stands, for tests and diagnostics.</summary>
    public ClipSpriteSettings CurrentSettings => _draft?.Current ?? SettingsDefaults.Current;

    /// <summary>
    /// Answers a tray exit request. Returns false when the user cancelled or a
    /// save failed, in which case the shell must not shut down.
    /// </summary>
    public bool TryCloseForExit(UnsavedPromptPurpose purpose = UnsavedPromptPurpose.Close)
    {
        if (_draft is null || !_draft.IsDirty)
        {
            return true;
        }

        return ResolveUnsavedChoice(purpose) switch
        {
            UnsavedCloseChoice.Save => SaveDraft(),
            UnsavedCloseChoice.Discard => DiscardDraft(),
            _ => false,
        };
    }

    /// <inheritdoc />
    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_forceClose)
        {
            e.Cancel = true;
            RequestCloseWithPolicy();
            return;
        }

        base.OnClosing(e);
    }

    private void OnWindowIsVisibleChanged(object? sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsVisible)
        {
            _forceClose = false;

            // Every open starts on 高亮, whatever page was left last time.
            NavHalo.IsChecked = true;
            ShowSection("halo");
        }
        else
        {
            HistoryPanelEmbedded.ReleaseDetailImage();
            GC.Collect(2, GCCollectionMode.Optimized, blocking: false, compacting: true);
        }
    }

    // ----------------------------------------------------------------- nav

    private void OnNavChanged(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string tag } || _sections.Count == 0)
        {
            return;
        }

        ShowSection(tag);
    }

    /// <summary>Shows one page. An unknown tag is ignored, not an exception.</summary>
    internal void ShowSection(string tag)
    {
        if (!NavSections.TryGetValue(tag, out var name))
        {
            return;
        }

        foreach (var (key, section) in _sections)
        {
            section.Visibility = string.Equals(key, name, StringComparison.Ordinal)
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        UpdatePreviewDock(name);

        // J-1: only the visible sample has been kept current, so the page the
        // user just switched to gets one settled redraw now and the emergence
        // play 160 ms later - the "切页" gesture.
        if (name is nameof(HaloSection) or nameof(SpriteSection))
        {
            PreviewNow();
            SchedulePreviewPlay();
        }

        PageScroll?.ScrollToTop();
    }

    /// <summary>
    /// H-6: the dock above the scrolling area shows the sample that belongs to
    /// the page on screen, and only those two pages have one. Both samples live
    /// in the same grid cell, so switching never moves the dock.
    /// </summary>
    private void UpdatePreviewDock(string sectionName)
    {
        var halo = string.Equals(sectionName, nameof(HaloSection), StringComparison.Ordinal);
        var sprite = string.Equals(sectionName, nameof(SpriteSection), StringComparison.Ordinal);

        HaloPreview.Visibility = halo ? Visibility.Visible : Visibility.Collapsed;
        SpritePreview.Visibility = sprite ? Visibility.Visible : Visibility.Collapsed;
        PreviewDock.Visibility = halo || sprite ? Visibility.Visible : Visibility.Collapsed;
    }

    // -------------------------------------------------------------- draft

    private ClipSpriteSettings Current => _draft?.Current ?? SettingsDefaults.Current;

    private void UpdateDraft(ClipSpriteSettings next)
    {
        if (_draft is null)
        {
            return;
        }

        var accentChanged = !string.Equals(
            _draft.Current.App.AccentColor,
            next.App.AccentColor,
            StringComparison.OrdinalIgnoreCase);
        var feedbackChanged = !Equals(_draft.Current.Feedback, next.Feedback);

        _draft.Update(next);
        UpdateStatus();

        if (accentChanged)
        {
            ApplyAccent(next.App.AccentColor);
        }

        if (feedbackChanged)
        {
            SchedulePreview();
        }
    }

    private void UpdateFeedback(Func<FeedbackSettings, FeedbackSettings> change)
    {
        var current = Current;
        UpdateDraft(current with { Feedback = change(current.Feedback) });
    }

    private void SchedulePreview()
    {
        _previewTimer.Stop();
        _previewTimer.Start();
    }

    /// <summary>
    /// Schedules the one emergence play of the visible sample (task M2-4I J-1).
    /// Called when a gesture ends - a slider release, a discrete control, a
    /// page switch - never per drag step.
    /// </summary>
    private void SchedulePreviewPlay()
    {
        _previewPlayTimer.Stop();
        _previewPlayTimer.Start();
    }

    /// <summary>Test seam: schedules the emergence play as a release would.</summary>
    internal void SchedulePreviewPlayForTests() => SchedulePreviewPlay();

    private void PreviewNow()
    {
        if (_draft is null)
        {
            return;
        }

        // The visible sample is refreshed from the draft, through the same
        // composer the real overlay uses. No overlay window, no animation
        // channel and no foreground probe. The hidden one is left alone: it
        // gets a fresh frame when its page becomes visible again (J-1). While
        // the emergence is on screen the animation already draws the draft's
        // values, so a settled redraw here would flash over it.
        var feedback = _draft.Current.Feedback;

        if (HaloPreview.Visibility == Visibility.Visible && !HaloPreview.IsPlaying)
        {
            HaloPreview.DataRoot = _dataRoot ?? string.Empty;
            HaloPreview.Update(feedback);
        }

        if (SpritePreview.Visibility == Visibility.Visible && !SpritePreview.IsPlaying)
        {
            SpritePreview.DataRoot = _dataRoot ?? string.Empty;
            SpritePreview.Update(feedback);
        }
    }

    /// <summary>
    /// Plays the visible sample once, at the draft's current values. The
    /// visible-only rule is what keeps one gesture at exactly one play start
    /// (J-1): the hidden sample is not rendered and not played at all.
    /// </summary>
    private void PreviewPlayNow()
    {
        if (_draft is null || _loading)
        {
            return;
        }

        var feedback = _draft.Current.Feedback;

        if (HaloPreview.Visibility == Visibility.Visible)
        {
            HaloPreview.DataRoot = _dataRoot ?? string.Empty;
            HaloPreview.UpdateAndPlay(feedback);
        }

        if (SpritePreview.Visibility == Visibility.Visible)
        {
            SpritePreview.DataRoot = _dataRoot ?? string.Empty;
            SpritePreview.UpdateAndPlay(feedback);
        }
    }

    /// <summary>
    /// A slider's release ends its gesture wherever the pointer came up - on the
    /// thumb (after a drag, which keeps mouse capture) or on the track (a
    /// direct jump). The preview-tunneling event reaches the slider in both
    /// cases, so this one hook covers both releases (J-1). Discrete controls
    /// play through their own Click/SelectionChanged, which fire after the
    /// XAML handler has already applied the draft.
    /// </summary>
    private void AttachPreviewReleaseHooks()
    {
        foreach (var slider in new[]
                 {
                     HaloIntensitySlider,
                     HaloSpreadSlider,
                     HaloThicknessSlider,
                     SpriteHeightSlider,
                     SpriteGapSlider,
                     SpriteOpacitySlider,
                     DurationSlider,
                 })
        {
            slider.PreviewMouseLeftButtonUp += (_, _) => SchedulePreviewPlay();
        }

        foreach (var item in new System.Windows.IInputElement[]
                 {
                     HaloToggle,
                     SpriteToggle,
                     ReduceMotionBox,
                     HaloLinkedBox,
                     HaloScopeSelection,
                     HaloScopeWindow,
                     HaloEdgeAll,
                     HaloEdgeTop,
                     HaloEdgeRight,
                     HaloEdgeBottom,
                     HaloEdgeLeft,

                     // Task M2-4K-R1: a direction chip is a discrete control like
                     // any other, and it was the one control with no play hook at
                     // all - so its draft change waited for the 250 ms settled
                     // redraw, which the window skips while a play is on screen.
                     // The Owner saw a direction that sometimes changed at once and
                     // sometimes only after a while.
                     SpriteDirectionDown,
                     SpriteDirectionUp,
                     SpriteDirectionLeft,
                     SpriteDirectionRight,
                 })
        {
            switch (item)
            {
                case System.Windows.Controls.RadioButton radio:
                    radio.Checked += (_, _) => SchedulePreviewPlay();
                    break;
                case System.Windows.Controls.Primitives.ButtonBase button:
                    button.Click += (_, _) => SchedulePreviewPlay();
                    break;
            }
        }

        HaloStyleBox.SelectionChanged += (_, _) => SchedulePreviewPlay();
        MotionPresetChoice.SelectionChanged += (_, _) => SchedulePreviewPlay();
        SpriteChoice.SelectionChanged += (_, _) => SchedulePreviewPlay();
    }

    /// <summary>Test seam: runs the debounced preview immediately.</summary>
    internal void FlushPreviewForTests() => PreviewNow();

    /// <summary>Diagnostic seam: drives the sprite upload handler with the seam path (task M2-4I J-5).</summary>
    internal string StatusTextForDiagnostic => StatusText.Text;

    internal void TriggerSpriteUploadForDiagnostic(string path)
    {
        UploadDialogOverride = () => path;
        OnSpriteUploadClick(this, new RoutedEventArgs());
    }

    private bool SaveDraft()
    {
        if (_draft is null)
        {
            return true;
        }

        _draft.MarkSaving();
        UpdateStatus();

        string? error;
        try
        {
            error = _save?.Invoke(_draft.Current);
        }
        catch (Exception exception)
        {
            error = exception.Message;
        }

        if (string.IsNullOrEmpty(error))
        {
            _draft.MarkSaved(_draft.Current, DateTime.Now);
            ApplyAccent(_draft.Current.App.AccentColor);
            UpdateStatus();
            return true;
        }

        _draft.MarkSaveFailed(error);
        UpdateStatus();
        return false;
    }

    private bool DiscardDraft()
    {
        if (_draft is null)
        {
            return true;
        }

        _draft.RevertToSaved();
        ApplyAccent(_draft.Saved.App.AccentColor);
        LoadIntoControls(_draft.Saved);
        PreviewNow();
        UpdateStatus();
        return true;
    }

    private UnsavedCloseChoice ResolveUnsavedChoice(UnsavedPromptPurpose purpose)
    {
        // A prompt is already open: raise it instead of stacking another. The
        // reason for the second request is the one already on screen, so there
        // is nothing new to ask.
        if (_promptOpen)
        {
            _openPrompt?.RaiseForAttention();
            return UnsavedCloseChoice.Cancel;
        }

        _promptOpen = true;
        try
        {
            if (UnsavedPromptOverride is not null)
            {
                return UnsavedPromptOverride();
            }

            var dialog = new UnsavedChangesDialog(purpose);
            if (IsVisible)
            {
                dialog.Owner = this;
            }
            else
            {
                // Centring on a hidden owner puts the prompt wherever that
                // window happened to sit, which on 2026-11-26 was behind
                // another program.
                dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            }

            _openPrompt = dialog;
            var accepted = dialog.ShowDialog();
            return accepted == true ? dialog.Choice : UnsavedCloseChoice.Cancel;
        }
        finally
        {
            _openPrompt = null;
            _promptOpen = false;
        }
    }

    /// <summary>
    /// Test seam: answers the unsaved prompt without showing a window. The
    /// product leaves this null.
    /// </summary>
    internal Func<UnsavedCloseChoice>? UnsavedPromptOverride { get; set; }

    private void RequestCloseWithPolicy()
    {
        if (_draft is null)
        {
            CloseWindow();
            return;
        }

        var action = UnsavedClosePolicy.Decide(
            _draft.IsDirty,
            isSystemSessionEnding: false,
            canSave: true);

        if (action == UnsavedCloseAction.CloseWithoutPrompt)
        {
            CloseWindow();
            return;
        }

        switch (ResolveUnsavedChoice(UnsavedPromptPurpose.Close))
        {
            case UnsavedCloseChoice.Save:
                if (SaveDraft())
                {
                    CloseWindow();
                }

                break;

            case UnsavedCloseChoice.Discard:
                DiscardDraft();
                CloseWindow();
                break;

            default:
                break;
        }
    }

    private void CloseWindow()
    {
        _forceClose = true;
        if (_requestClose is not null)
        {
            _requestClose();
        }
        else
        {
            Close();
        }
    }

    private void UpdateStatus()
    {
        if (StatusText is null || _draft is null)
        {
            return;
        }

        var state = _draft.State;
        StatusText.Text = SettingsBarStatus.Text(state, _draft.SavedAt, _draft.LastError);
        StatusText.SetResourceReference(
            TextBlock.ForegroundProperty,
            SettingsBarStatus.IsError(state) ? "CsDanger" : "CsTextSecondary");
        SaveButton.IsEnabled = SettingsBarStatus.CanSave(state);
        CancelButton.IsEnabled = SettingsBarStatus.CanCancel(state);
    }

    // --------------------------------------------------------- load values

    private void LoadIntoControls(ClipSpriteSettings settings)
    {
        _loading = true;
        try
        {
            SelectOrAdd(RetentionBox, settings.History.RetentionCount);
            SelectOrAdd(PreviewLinesBox, settings.History.PreviewLines);
            SelectOrAdd(QuotaBox, settings.History.DiskQuotaMb);
            SelectOrAdd(MaxItemBox, settings.History.MaxItemMb);

            MinimizeRadio.IsChecked = settings.App.CloseBehavior == CloseBehavior.MinimizeToTray;
            ExitRadio.IsChecked = settings.App.CloseBehavior == CloseBehavior.Exit;
            PauseBox.IsChecked = settings.Capture.Paused;
            PrivacyProtectionBox.IsChecked = settings.Capture.PrivacyProtectionEnabled;
            StartupBox.IsChecked = settings.App.RunAtStartup;
            AutoRestartBox.IsChecked = settings.Supervisor.AutoRestart;
            HotKeyText.Text = string.IsNullOrWhiteSpace(settings.App.HotKey)
                ? "（未设置）"
                : settings.App.HotKey;
            StartupAnnouncementBox.IsChecked = settings.App.StartupAnnouncement;

            var style = ThemeManager.NormalizeStyle(settings.App.ThemeStyle);
            var mode = ThemeManager.NormalizeMode(settings.App.ThemeMode);
            ThemeMicaRadio.IsChecked = style == ThemeManager.StyleMica;
            ThemeMechaRadio.IsChecked = style == ThemeManager.StyleMecha;
            ThemePopRadio.IsChecked = style == ThemeManager.StylePop;
            ThemeCyberRadio.IsChecked = style == ThemeManager.StyleCyber;
            ModeLightRadio.IsChecked = mode == ThemeManager.ModeLight;
            ModeDarkRadio.IsChecked = mode == ThemeManager.ModeDark;
            ThemeManager.Apply(style, mode, settings.App.AccentColor);

            var feedback = settings.Feedback;
            HaloToggle.IsChecked = feedback.HaloEnabled;
            SpriteToggle.IsChecked = feedback.SpriteEnabled;
            // Every slider reads 0-100 % (H-5); the pixel range it maps onto is
            // declared once in FeedbackParameterRanges.
            HaloThicknessSlider.Value = FeedbackParameterRanges.HaloThickness.ToPercent(feedback.HaloThicknessPx);
            SpriteHeightSlider.Value = FeedbackParameterRanges.SpriteSize.ToPercent(feedback.SpriteTargetHeightPx);
            SpriteOpacitySlider.Value = Math.Clamp(feedback.SpriteOpacity * 100.0, 0, 100);
            DurationSlider.Value = feedback.TotalDurationMs / 1000.0;
            ReduceMotionBox.IsChecked = feedback.ReduceMotion;
            HaloLinkedBox.IsChecked = feedback.HaloLinkedToSprite;
            HaloSpreadSlider.Value = FeedbackParameterRanges.HaloSpread.ToPercent(feedback.HaloSpreadPx);
            HaloIntensitySlider.Value = feedback.HaloIntensityPercent;
            SpriteGapSlider.Value = FeedbackParameterRanges.SpriteGap.ToPercent(feedback.SpriteGapPx);
            PreviewCharsSlider.Value = settings.History.PreviewCharsPerLine;
            DetailFontSlider.Value = DetailFontIndex(settings.History.DetailFontSize);

            SelectHaloStyle(feedback.HaloStyleId);
            UpdateDetailFontLabel();
            UpdateHaloThicknessLabel();
            UpdateHaloSpreadLabel();
            UpdateHaloIntensityLabel();
            UpdateSpriteHeightLabel();
            UpdateSpriteGapLabel();
            UpdateSpriteOpacityLabel();
            UpdateDurationLabel();
            UpdatePreviewCharsLabel();

            var windowScope = string.Equals(feedback.HaloAnchor, "window", StringComparison.OrdinalIgnoreCase);
            HaloScopeWindow.IsChecked = windowScope;
            HaloScopeSelection.IsChecked = !windowScope;
            UpdateHaloScopeRows(windowScope);
            UpdateHaloEdgeChips(HaloEdgeText.Parse(feedback.HaloEdges));
            UpdateSpriteAnchorRadios(feedback.SpriteAnchor);
            UpdateSpriteDirectionChips(SpriteDirectionText.Parse(feedback.SpriteDirection));
            UpdateHaloSlots(feedback.HaloPalette);
            UpdateHaloSelection(feedback.HaloColorArgb);
            UpdateHaloStyleControls(feedback.HaloStyleId);
            SelectMotionPreset(feedback.MotionPresetId);
            RefreshSpriteChoices(feedback.SpriteId);
            ApplyAccent(settings.App.AccentColor);
            LoadAccentSlots(settings.App);
            UpdateDataUsage();
            RefreshDiagnostics(settings);
        }
        finally
        {
            _loading = false;
        }
    }

    private static void SelectOrAdd(ComboBox box, int value)
    {
        if (box.ItemsSource is IEnumerable<int> values)
        {
            var list = values.ToList();
            if (!list.Contains(value))
            {
                list.Add(value);
                list.Sort();
                box.ItemsSource = list;
            }
        }

        box.SelectedItem = value;
    }

    private void UpdatePaths()
    {
        DataPathText.Text = _dataRoot ?? string.Empty;
        LogPathText.Text = string.IsNullOrEmpty(_dataRoot)
            ? string.Empty
            : Path.Combine(_dataRoot, "logs");
    }

    private void UpdateDataUsage()
    {
        if (string.IsNullOrEmpty(_dataRoot) || !Directory.Exists(_dataRoot))
        {
            DataUsageText.Text = "数据目录尚未创建";
            return;
        }

        try
        {
            long bytes = 0;
            var files = 0;
            foreach (var file in Directory.EnumerateFiles(_dataRoot, "*", SearchOption.AllDirectories))
            {
                files++;
                bytes += new FileInfo(file).Length;
            }

            DataUsageText.Text = FormatSize(bytes) + " · " + files.ToString(CultureInfo.InvariantCulture) + " 个文件";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            DataUsageText.Text = "无法读取用量";
        }
    }

    private static string FormatSize(long bytes) => bytes switch
    {
        < 1024 => bytes.ToString(CultureInfo.InvariantCulture) + " B",
        < 1024 * 1024 => (bytes / 1024.0).ToString("0.#", CultureInfo.InvariantCulture) + " KB",
        _ => (bytes / (1024.0 * 1024.0)).ToString("0.#", CultureInfo.InvariantCulture) + " MB",
    };

    // --------------------------------------------------------------- events

    private void OnRetentionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || _draft is null || RetentionBox.SelectedItem is not int retention)
        {
            return;
        }

        var current = Current;
        UpdateDraft(current with { History = current.History with { RetentionCount = retention } });
    }

    private void OnPreviewLinesChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || _draft is null || PreviewLinesBox.SelectedItem is not int lines)
        {
            return;
        }

        var current = Current;
        UpdateDraft(current with { History = current.History with { PreviewLines = lines } });
    }

    private void OnPreviewCharsChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        UpdatePreviewCharsLabel();

        if (_loading || _draft is null)
        {
            return;
        }

        var current = Current;
        UpdateDraft(current with
        {
            History = current.History with { PreviewCharsPerLine = (int)e.NewValue },
        });
    }

    private void UpdatePreviewCharsLabel()
    {
        if (PreviewCharsLabel is not null)
        {
            PreviewCharsLabel.Text = ((int)PreviewCharsSlider.Value).ToString(CultureInfo.InvariantCulture);
        }
    }

    private void OnQuotaChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || _draft is null || QuotaBox.SelectedItem is not int quota)
        {
            return;
        }

        var current = Current;
        UpdateDraft(current with { History = current.History with { DiskQuotaMb = quota } });
    }

    private void OnMaxItemChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || _draft is null || MaxItemBox.SelectedItem is not int max)
        {
            return;
        }

        var current = Current;
        UpdateDraft(current with { History = current.History with { MaxItemMb = max } });
    }

    private void OnCloseBehaviorChanged(object sender, RoutedEventArgs e)
    {
        if (_loading || _draft is null)
        {
            return;
        }

        var behavior = ExitRadio.IsChecked == true ? CloseBehavior.Exit : CloseBehavior.MinimizeToTray;
        var current = Current;
        UpdateDraft(current with { App = current.App with { CloseBehavior = behavior } });
    }

    private void OnPauseChanged(object sender, RoutedEventArgs e)
    {
        if (_loading || _draft is null)
        {
            return;
        }

        var current = Current;
        UpdateDraft(current with { Capture = current.Capture with { Paused = PauseBox.IsChecked == true } });
    }

    private void OnPrivacyProtectionChanged(object sender, RoutedEventArgs e)
    {
        if (_loading || _draft is null)
        {
            return;
        }

        var current = Current;
        UpdateDraft(current with
        {
            Capture = current.Capture with { PrivacyProtectionEnabled = PrivacyProtectionBox.IsChecked == true },
        });
    }

    private void OnAutoRestartChanged(object sender, RoutedEventArgs e)
    {
        if (_loading || _draft is null)
        {
            return;
        }

        var current = Current;
        UpdateDraft(current with
        {
            Supervisor = current.Supervisor with { AutoRestart = AutoRestartBox.IsChecked == true },
        });
    }

    private void OnStartupChanged(object sender, RoutedEventArgs e)
    {
        if (_loading || _draft is null)
        {
            return;
        }

        var current = Current;
        UpdateDraft(current with { App = current.App with { RunAtStartup = StartupBox.IsChecked == true } });
    }

    /// <summary>
    /// Puts the startup switch where the registry actually is.
    /// </summary>
    /// <remarks>
    /// Task M2-4J F-12: the shell writes the Run key on save. When that write is
    /// refused it calls this so the page cannot keep showing an "on" that the
    /// registry does not have.
    /// </remarks>
    public void ShowStartupState(bool enabled)
    {
        if (_draft is null)
        {
            return;
        }

        _loading = true;
        try
        {
            StartupBox.IsChecked = enabled;
        }
        finally
        {
            _loading = false;
        }

        var current = Current;
        _draft.Update(current with { App = current.App with { RunAtStartup = enabled } });
    }

    // --- S3: global hot-key recording -------------------------------------

    private void OnStartupAnnouncementChanged(object sender, RoutedEventArgs e)
    {
        if (_loading || _draft is null)
        {
            return;
        }

        var current = Current;
        UpdateDraft(current with
        {
            App = current.App with { StartupAnnouncement = StartupAnnouncementBox.IsChecked == true },
        });
    }

    private void OnRecordHotKey(object sender, RoutedEventArgs e)
    {
        _recordingHotKey = true;
        RecordHotKeyButton.Content = "按组合键…（Esc 取消）";
        HotKeyText.Text = "请按下组合键…";
    }

    private void OnClearHotKey(object sender, RoutedEventArgs e)
    {
        _recordingHotKey = false;
        RecordHotKeyButton.Content = "录制";
        if (_loading || _draft is null)
        {
            return;
        }

        var current = Current;
        UpdateDraft(current with { App = current.App with { HotKey = string.Empty } });
        HotKeyText.Text = "（未设置）";
    }

    /// <summary>Handles a key while the recorder is active; returns false if not recording.</summary>
    private bool HandleHotKeyRecording(KeyEventArgs e)
    {
        if (!_recordingHotKey)
        {
            return false;
        }

        e.Handled = true;
        if (e.Key == Key.Escape)
        {
            _recordingHotKey = false;
            RecordHotKeyButton.Content = "录制";
            HotKeyText.Text = Current.App.HotKey is { Length: > 0 } h ? h : "（未设置）";
            return true;
        }

        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var modifiers = Keyboard.Modifiers;
        var hasModifier = modifiers.HasFlag(ModifierKeys.Control)
            || modifiers.HasFlag(ModifierKeys.Alt)
            || modifiers.HasFlag(ModifierKeys.Shift)
            || modifiers.HasFlag(ModifierKeys.Windows);
        if (!hasModifier || key == Key.LeftCtrl || key == Key.RightCtrl
            || key == Key.LeftAlt || key == Key.RightAlt || key == Key.LeftShift
            || key == Key.RightShift || key == Key.LWin || key == Key.RWin
            || key == Key.System || key == Key.None)
        {
            StatusText.Text = "快捷键需要至少一个修饰键（Ctrl / Alt / Shift / Win）";
            return true;
        }

        var text = HotKeyRecordingText(modifiers, key);
        var (ok, _, reason) = ClipSprite.Shell.Settings.HotKeyText.Parse(text);
        if (!ok)
        {
            StatusText.Text = "无法录制该组合：" + reason;
            return true;
        }

        _recordingHotKey = false;
        RecordHotKeyButton.Content = "录制";
        HotKeyText.Text = text;
        var current = Current;
        UpdateDraft(current with { App = current.App with { HotKey = text } });
        return true;
    }

    private static string HotKeyRecordingText(ModifierKeys modifiers, Key key)
    {
        var parts = new List<string>();
        if (modifiers.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
        if (modifiers.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (modifiers.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (modifiers.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        parts.Add(key.ToString());
        return string.Join("+", parts);
    }

    private void OnFeedbackChanged(object sender, RoutedEventArgs e)
    {
        if (_loading || _draft is null)
        {
            return;
        }

        UpdateFeedback(feedback => feedback with
        {
            HaloEnabled = HaloToggle.IsChecked == true,
            SpriteEnabled = SpriteToggle.IsChecked == true,
            ReduceMotion = ReduceMotionBox.IsChecked == true,
            HaloLinkedToSprite = HaloLinkedBox.IsChecked == true,
        });
    }

    // ---------------------------------------------------------- halo slots

    /// <summary>
    /// Builds the five fixed colour slots and the separate colour-wheel button.
    /// </summary>
    /// <remarks>
    /// The five slots never move: slot 3 stays the third dot whatever was used
    /// most recently. The wheel is its own 24 px button rather than a sixth
    /// slot, because picking a temporary colour must not overwrite a slot.
    /// Hovering a slot reveals a 10 px pencil that edits that slot in place.
    /// </remarks>
    private void BuildHaloSlots()
    {
        for (var index = 0; index < HaloPalette.SlotCount; index++)
        {
            var id = "halo-slot-" + index.ToString(CultureInfo.InvariantCulture);
            var pencilId = "halo-edit-" + index.ToString(CultureInfo.InvariantCulture);

            var dot = new Ellipse
            {
                Width = 18,
                Height = 18,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                StrokeThickness = 1,
            };

            var ring = new Ellipse
            {
                Width = 22,
                Height = 22,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                StrokeThickness = 1.5,
                Visibility = Visibility.Collapsed,
                IsHitTestVisible = false,
            };
            ring.SetResourceReference(Shape.StrokeProperty, "CsAccent");

            var dotHost = new Grid
            {
                Width = 22,
                Height = 22,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Bottom,
            };
            dotHost.Children.Add(dot);
            dotHost.Children.Add(ring);

            var haloPencilGlyph = new TextBlock
            {
                Text = "✎",
                FontSize = 7,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            haloPencilGlyph.SetResourceReference(TextBlock.ForegroundProperty, "CsTextSecondary");
            var haloPencilBox = new Border
            {
                Width = 10,
                Height = 10,
                CornerRadius = new CornerRadius(3),
                Child = haloPencilGlyph,
            };
            haloPencilBox.SetResourceReference(Border.BackgroundProperty, "CsFillStrong");

            var pencil = new Button
            {
                Width = 20,
                Height = 20,
                MinWidth = 20,
                MinHeight = 20,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Padding = new Thickness(0),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Style = (Style)FindResource("CsPencilButton"),
                Tag = pencilId,
                Focusable = true,
                IsTabStop = true,
                Opacity = 0,
                ToolTip = "编辑这个颜色",
                Content = haloPencilBox,
            };

            AutomationProperties.SetAutomationId(pencil, pencilId);
            AutomationProperties.SetName(pencil, "编辑第 " + (index + 1).ToString(CultureInfo.InvariantCulture) + " 个颜色");
            AutomationProperties.SetHelpText(pencil, "打开取色窗口，只修改这个颜色槽");

            var content = new Grid { Width = 32, Height = 32 };
            content.Children.Add(dotHost);
            content.Children.Add(pencil);

            var slot = new Button
            {
                Width = 32,
                Height = 32,
                Margin = new Thickness(0, 0, 12, 0),
                Style = (Style)FindResource("CsSlotButton"),
                Tag = id,
                Content = content,
                ToolTip = "固定颜色槽 " + (index + 1).ToString(CultureInfo.InvariantCulture),
            };

            AutomationProperties.SetAutomationId(slot, id);
            AutomationProperties.SetName(slot, "固定颜色槽 " + (index + 1).ToString(CultureInfo.InvariantCulture));

            _slotFills.Add(dot);
            _slotRings.Add(ring);
            _slotPencils.Add(pencil);

            slot.Click += OnHaloSlotClick;
            slot.Click += (_, _) => SchedulePreviewPlay();
            pencil.Click += OnHaloEditClick;
            pencil.Click += (_, _) => SchedulePreviewPlay();

            // Opacity rather than Visibility: an invisible pencil could not be
            // reached with Tab. It is fully transparent until the slot is
            // hovered or holds keyboard focus, and hit-testable either way.
            void SyncPencil() => pencil.Opacity = slot.IsKeyboardFocusWithin ? 1 : 0;

            slot.MouseEnter += (_, _) => pencil.Opacity = 1;
            slot.MouseLeave += (_, _) => SyncPencil();
            slot.IsKeyboardFocusWithinChanged += (_, _) => SyncPencil();
            pencil.GotKeyboardFocus += (_, _) => pencil.Opacity = 1;
            pencil.LostKeyboardFocus += (_, _) => SyncPencil();

            HaloSlotsPanel.Children.Add(slot);
        }

        // The wheel button is visually separate: 24 px of wheel with a wider
        // gap so it does not read as slot six.
        var wheelRing = new Ellipse
        {
            Width = 24,
            Height = 24,
            StrokeThickness = 1.5,
        };
        wheelRing.SetResourceReference(Shape.StrokeProperty, "CsHairline");

        var wheelContent = new Grid { Width = 24, Height = 24 };
        wheelContent.Children.Add(new Image
        {
            Width = 20,
            Height = 20,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Source = ColorWheel.RenderThumbnail(48),
            Stretch = Stretch.Uniform,
        });
        wheelContent.Children.Add(wheelRing);

        var wheel = new Button
        {
            Width = 24,
            Height = 24,
            Margin = new Thickness(12, 0, 0, 0),
            Style = (Style)FindResource("CsSlotButton"),
            Tag = "halo-slot-wheel",
            Content = wheelContent,
            ToolTip = "选择任意颜色（只影响当前颜色，不改动固定槽）",
        };

        AutomationProperties.SetAutomationId(wheel, "halo-slot-wheel");
        AutomationProperties.SetName(wheel, "选择任意颜色…");
        wheel.Click += OnHaloSlotClick;
        HaloSlotsPanel.Children.Add(wheel);
    }

    private void UpdateHaloSlots(string? palette)
    {
        var colors = HaloPalette.Parse(palette);

        for (var index = 0; index < _slotColors.Length; index++)
        {
            var argb = HexColor.TryParse(colors[index], out var parsed) ? parsed : 0u;
            _slotColors[index] = argb;

            var fill = _slotFills[index];
            fill.Fill = argb == 0 ? Brushes.Transparent : new SolidColorBrush(ToColor(argb));
            fill.SetResourceReference(Shape.StrokeProperty, "CsHairline");
            fill.StrokeDashArray = argb == 0 ? new DoubleCollection { 2, 2 } : null;
        }
    }

    private void UpdateHaloSelection(uint argb)
    {
        for (var index = 0; index < _slotRings.Count; index++)
        {
            // The slots store #RRGGBB while the live colour carries an alpha, so
            // the comparison has to force both to opaque first (D10).
            _slotRings[index].Visibility = HaloPalette.Matches(_slotColors[index], argb)
                ? Visibility.Visible
                : Visibility.Collapsed;
        }
    }

    private void UpdateHaloStyleControls(string styleId)
    {
        var soft = string.Equals(styleId, "soft", StringComparison.OrdinalIgnoreCase);

        if (HaloSpreadSlider is not null)
        {
            HaloSpreadSlider.IsEnabled = soft;
            HaloIntensitySlider.IsEnabled = true;
            HaloThicknessRow.IsEnabled = !soft;
        }
    }

    private void PopulateHaloChoices()
    {
        HaloStyleBox.SelectedValuePath = nameof(HaloStyleChoice.Id);
        HaloStyleBox.ItemsSource = HaloStyles
            .Select(style => new HaloStyleChoice(style.Id, style.Label))
            .ToList();
        HaloStyleBox.SelectedValue = SettingsDefaults.DefaultHaloStyleId;
    }

    private void PopulateMotionPresets()
    {
        MotionPresetChoice.SelectedValuePath = nameof(MotionChoice.Id);
        MotionPresetChoice.ItemsSource = MotionPresets.All
            .Select(preset => new MotionChoice(preset.Id, LabelFor(preset.Id)))
            .ToList();
    }

    private static string LabelFor(string id) =>
        MotionLabels.TryGetValue(id, out var label) ? label : id;

    private static Color ToColor(uint argb) => Color.FromArgb(
        (byte)(argb >> 24),
        (byte)(argb >> 16),
        (byte)(argb >> 8),
        (byte)argb);

    private void UpdateHaloThicknessLabel()
    {
        if (HaloThicknessLabel is null)
        {
            return;
        }

        HaloThicknessLabel.Text = (int)Math.Round(HaloThicknessSlider.Value) + " %";
    }

    private void UpdateSpriteHeightLabel()
    {
        if (SpriteHeightLabel is null)
        {
            return;
        }

        SpriteHeightLabel.Text = (int)Math.Round(SpriteHeightSlider.Value) + " %";
    }

    private void UpdateSpriteGapLabel()
    {
        if (SpriteGapLabel is not null)
        {
            SpriteGapLabel.Text = (int)Math.Round(SpriteGapSlider.Value) + " %";
        }
    }

    private void UpdateSpriteOpacityLabel()
    {
        if (SpriteOpacityLabel is not null)
        {
            SpriteOpacityLabel.Text = (int)SpriteOpacitySlider.Value + "%";
        }
    }

    private static int DetailFontIndex(int detailFontSize)
    {
        var index = Array.IndexOf(SettingsDefaults.DetailFontSizes, detailFontSize);
        return index >= 0 ? index : Array.IndexOf(SettingsDefaults.DetailFontSizes, SettingsDefaults.DefaultDetailFontSize);
    }

    private static int DetailFontSizeAt(double sliderValue)
    {
        var index = Math.Clamp((int)Math.Round(sliderValue), 0, SettingsDefaults.DetailFontSizes.Length - 1);
        return SettingsDefaults.DetailFontSizes[index];
    }

    private void UpdateDetailFontLabel()
    {
        if (DetailFontLabel is not null)
        {
            DetailFontLabel.Text = DetailFontSizeAt(DetailFontSlider.Value)
                .ToString(CultureInfo.InvariantCulture);
        }
    }

    private void OnDetailFontChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        UpdateDetailFontLabel();

        var size = DetailFontSizeAt(e.NewValue);
        HistoryPanelEmbedded.DetailFontSize = size;

        if (_loading || _draft is null)
        {
            return;
        }

        UpdateDraft(_draft.Current with
        {
            History = _draft.Current.History with { DetailFontSize = size },
        });
    }

    private void UpdateDurationLabel()
    {
        if (DurationLabel is null)
        {
            return;
        }

        DurationLabel.Text = DurationSlider.Value.ToString("0.0", CultureInfo.InvariantCulture) + " s";
    }

    private void UpdateHaloSpreadLabel()
    {
        if (HaloSpreadLabel is not null)
        {
            HaloSpreadLabel.Text = (int)Math.Round(HaloSpreadSlider.Value) + " %";
        }
    }

    private void UpdateHaloIntensityLabel()
    {
        if (HaloIntensityLabel is not null)
        {
            HaloIntensityLabel.Text = (int)Math.Round(HaloIntensitySlider.Value) + " %";
        }
    }

    private void SelectMotionPreset(string id)
    {
        MotionPresetChoice.SelectedValue = LabelFor(id) == id ? MotionPresets.DefaultId : id;
        if (MotionPresetChoice.SelectedItem is null)
        {
            MotionPresetChoice.SelectedValue = MotionPresets.DefaultId;
        }
    }

    private void OnHaloSlotClick(object sender, RoutedEventArgs e)
    {
        if (_loading || _draft is null || sender is not FrameworkElement { Tag: string id })
        {
            return;
        }

        e.Handled = true;

        if (id != "halo-slot-wheel"
            && int.TryParse(id.AsSpan("halo-slot-".Length), out var index)
            && index >= 0
            && index < _slotColors.Length
            && _slotColors[index] != 0)
        {
            var argb = _slotColors[index] | 0xFF000000u;
            UpdateHaloSelection(argb);
            UpdateFeedback(feedback => feedback with { HaloColorArgb = argb });
            return;
        }

        if (PickColor(Current.Feedback.HaloColorArgb, slotIndex: null) is { } chosen)
        {
            UpdateFeedback(feedback => feedback with { HaloColorArgb = chosen | 0xFF000000u });
            UpdateHaloSelection(chosen);
        }
    }

    private void OnHaloEditClick(object sender, RoutedEventArgs e)
    {
        if (_loading || _draft is null || sender is not FrameworkElement { Tag: string id })
        {
            return;
        }

        e.Handled = true;

        if (!int.TryParse(id.AsSpan("halo-edit-".Length), out var index)
            || index < 0
            || index >= _slotColors.Length)
        {
            return;
        }

        var start = _slotColors[index] == 0
            ? Current.Feedback.HaloColorArgb
            : _slotColors[index] | 0xFF000000u;

        if (PickColor(start, index) is not { } chosen)
        {
            return;
        }

        var palette = HaloPalette.Set(Current.Feedback.HaloPalette, index, HexColor.ToHex(chosen));

        UpdateFeedback(feedback => feedback with
        {
            HaloPalette = palette,
            HaloColorArgb = chosen | 0xFF000000u,
        });

        UpdateHaloSlots(palette);
        UpdateHaloSelection(chosen);
    }

    /// <summary>
    /// Test seam: when set, the pencil and wheel call this instead of opening
    /// the modal picker. The product leaves it null.
    /// </summary>
    internal Func<uint, int?, uint?>? ColorPickerOverride { get; set; }

    private uint? PickColor(uint start, int? slotIndex)
    {
        if (ColorPickerOverride is not null)
        {
            return ColorPickerOverride(start, slotIndex);
        }

        if (_draft is null)
        {
            return null;
        }

        var history = HaloColorHistory.Parse(Current.Feedback.HaloColorHistory);
        var picker = new HaloColorPickerWindow(start, history, slotIndex)
        {
            Owner = this,
        };

        return picker.ShowDialog() == true ? picker.SelectedArgb : null;
    }

    private void OnHaloStyleChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || _draft is null || HaloStyleBox.SelectedItem is not HaloStyleChoice choice)
        {
            return;
        }

        UpdateHaloStyleControls(choice.Id);
        UpdateFeedback(feedback => feedback with { HaloStyleId = choice.Id });
    }

    private void OnHaloSpreadChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        UpdateHaloSpreadLabel();

        if (_loading || _draft is null)
        {
            return;
        }

        UpdateFeedback(feedback => feedback with
        {
            HaloSpreadPx = FeedbackParameterRanges.HaloSpread.FromPercent(e.NewValue),
        });
    }

    private void OnHaloIntensityChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        UpdateHaloIntensityLabel();

        if (_loading || _draft is null)
        {
            return;
        }

        UpdateFeedback(feedback => feedback with
        {
            HaloIntensityPercent = (int)Math.Round(e.NewValue),
        });
    }

    private void OnHaloScopeChanged(object sender, RoutedEventArgs e)
    {
        if (_loading || _draft is null)
        {
            return;
        }

        var windowScope = HaloScopeWindow.IsChecked == true;
        UpdateHaloScopeRows(windowScope);
        UpdateFeedback(feedback => feedback with { HaloAnchor = windowScope ? "window" : "selection" });
    }

    private void UpdateHaloScopeRows(bool windowScope)
    {
        if (HaloEdgesRow is null)
        {
            return;
        }

        HaloEdgesRow.Visibility = Visibility.Visible;
        HaloEdgesRow.IsEnabled = windowScope;
        HaloEdgesRow.Opacity = windowScope ? 1.0 : DisabledRowOpacity;
    }

    private void OnHaloEdgeClick(object sender, RoutedEventArgs e)
    {
        if (_loading || _draft is null || sender is not ToggleButton { Tag: string tag })
        {
            return;
        }

        var mask = HaloEdgeText.Parse(Current.Feedback.HaloEdges);

        if (string.Equals(tag, "all", StringComparison.Ordinal))
        {
            mask = HaloEdgeMask.All;
        }
        else
        {
            var edge = HaloEdgeText.Parse(tag);
            mask = ((ToggleButton)sender).IsChecked == true
                ? mask | edge
                : mask & ~edge;

            if (mask == HaloEdgeMask.None)
            {
                mask = HaloEdgeMask.All;
            }
        }

        UpdateHaloEdgeChips(mask);
        UpdateFeedback(feedback => feedback with { HaloEdges = HaloEdgeText.Format(mask) });
    }

    private void UpdateHaloEdgeChips(HaloEdgeMask mask)
    {
        if (HaloEdgeAll is null)
        {
            return;
        }

        var normalized = HaloBandGeometry.Normalize(mask);
        var all = normalized == HaloEdgeMask.All;

        HaloEdgeAll.IsChecked = all;
        HaloEdgeTop.IsChecked = normalized.HasFlag(HaloEdgeMask.Top);
        HaloEdgeBottom.IsChecked = normalized.HasFlag(HaloEdgeMask.Bottom);
        HaloEdgeLeft.IsChecked = normalized.HasFlag(HaloEdgeMask.Left);
        HaloEdgeRight.IsChecked = normalized.HasFlag(HaloEdgeMask.Right);
    }

    private void OnSpriteAnchorChanged(object sender, RoutedEventArgs e)
    {
        if (_loading || _draft is null)
        {
            return;
        }

        var anchor = SpriteAnchorCursor.IsChecked == true ? "cursor" : "selection";
        UpdateFeedback(feedback => feedback with { SpriteAnchor = anchor });
    }

    private void UpdateSpriteAnchorRadios(string? anchor)
    {
        if (SpriteAnchorSelection is null || SpriteAnchorCursor is null)
        {
            return;
        }

        var isCursor = string.Equals(anchor, "cursor", StringComparison.OrdinalIgnoreCase);
        SpriteAnchorSelection.IsChecked = !isCursor;
        SpriteAnchorCursor.IsChecked = isCursor;
    }

    private void OnSpriteDirectionClick(object sender, RoutedEventArgs e)
    {
        if (_loading || _draft is null || sender is not ToggleButton { Tag: string tag })
        {
            return;
        }

        var direction = SpriteDirectionText.Parse(tag);
        UpdateSpriteDirectionChips(direction);
        UpdateFeedback(feedback => feedback with { SpriteDirection = SpriteDirectionText.Format(direction) });
    }

    private void UpdateSpriteDirectionChips(SpriteDirection direction)
    {
        if (SpriteDirectionDown is null)
        {
            return;
        }

        SpriteDirectionDown.IsChecked = direction == SpriteDirection.Down;
        SpriteDirectionUp.IsChecked = direction == SpriteDirection.Up;
        SpriteDirectionLeft.IsChecked = direction == SpriteDirection.Left;
        SpriteDirectionRight.IsChecked = direction == SpriteDirection.Right;
    }

    private void OnSpriteGapChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        UpdateSpriteGapLabel();

        if (_loading || _draft is null)
        {
            return;
        }

        UpdateFeedback(feedback => feedback with
        {
            SpriteGapPx = FeedbackParameterRanges.SpriteGap.FromPercent(e.NewValue),
        });
    }

    private void SelectHaloStyle(string? styleId)
    {
        var id = HaloStyles.Any(style => string.Equals(style.Id, styleId, StringComparison.OrdinalIgnoreCase))
            ? styleId!.ToLowerInvariant()
            : SettingsDefaults.DefaultHaloStyleId;

        HaloStyleBox.SelectedValue = id;
    }

    private void OnHaloThicknessChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        UpdateHaloThicknessLabel();

        if (_loading || _draft is null)
        {
            return;
        }

        UpdateFeedback(feedback => feedback with
        {
            HaloThicknessPx = FeedbackParameterRanges.HaloThickness.FromPercent(e.NewValue),
        });
    }

    private void OnSpriteHeightChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        UpdateSpriteHeightLabel();

        if (_loading || _draft is null)
        {
            return;
        }

        UpdateFeedback(feedback => feedback with
        {
            SpriteTargetHeightPx = FeedbackParameterRanges.SpriteSize.FromPercent(e.NewValue),
        });
    }

    private void OnSpriteOpacityChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        UpdateSpriteOpacityLabel();

        if (_loading || _draft is null)
        {
            return;
        }

        UpdateFeedback(feedback => feedback with { SpriteOpacity = Math.Clamp(e.NewValue / 100.0, 0, 1) });
    }

    private void OnDurationChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        UpdateDurationLabel();

        if (_loading || _draft is null)
        {
            return;
        }

        UpdateFeedback(feedback => feedback with
        {
            TotalDurationMs = (int)Math.Round(e.NewValue * 1000),
        });
    }

    private void OnMotionPresetChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || _draft is null || MotionPresetChoice.SelectedValue is not string id)
        {
            return;
        }

        UpdateFeedback(feedback => feedback with { MotionPresetId = id });
    }

    // ------------------------------------------------------------ sprites

    private void RefreshSpriteChoices(string? selectedId)
    {
        if (string.IsNullOrEmpty(_dataRoot))
        {
            return;
        }

        var dimensions = ReadSpriteDimensions();
        var items = SpriteCatalog.All(_dataRoot)
            .Select(sprite => CreateSpriteOption(sprite, dimensions))
            .ToList();

        SpriteChoice.SelectedValuePath = nameof(SpriteOption.Id);
        SpriteChoice.ItemsSource = items;
        SpriteChoice.SelectedValue = selectedId ?? SettingsDefaults.DefaultSpriteId;

        if (SpriteChoice.SelectedItem is null && items.Count > 0)
        {
            SpriteChoice.SelectedIndex = 0;
        }

        var custom = items.Count(option => option.CanDelete);
        _ =  custom == 0
            ? "内置 " + SpriteCatalog.BuiltInEmoji.Count + " 个系统表情；也可以上传自己的图片。"
            : "内置 " + SpriteCatalog.BuiltInEmoji.Count + " 个系统表情，自定义 " + custom + " 个。";
    }

    private static Dictionary<string, CustomSpriteManifestEntry> ReadSpriteDimensions(string? dataRoot)
    {
        try
        {
            return string.IsNullOrEmpty(dataRoot)
                ? []
                : CustomSpriteStore.ReadManifest(dataRoot).Entries
                    .ToDictionary(entry => entry.Id, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            return [];
        }
    }

    private Dictionary<string, CustomSpriteManifestEntry> ReadSpriteDimensions() =>
        ReadSpriteDimensions(_dataRoot);

    private SpriteOption CreateSpriteOption(
        SpriteDefinition sprite,
        IReadOnlyDictionary<string, CustomSpriteManifestEntry> dimensions)
    {
        if (sprite.IsBuiltInImage)
        {
            return new SpriteOption(
                sprite,
                sprite.DisplayName,
                "内置",
                Glyph: string.Empty,
                Thumbnail: LoadThumbnail(_thumbnails.Get(sprite, 32)),
                CanDelete: false);
        }

        if (!sprite.IsCustom)
        {
            return new SpriteOption(
                sprite,
                sprite.DisplayName,
                "内置",
                Glyph: sprite.PayloadPath,
                Thumbnail: null,
                CanDelete: false);
        }

        var type = dimensions.TryGetValue(sprite.Id, out var entry)
            ? "自定义 · " + entry.Width.ToString(CultureInfo.InvariantCulture)
                + "×" + entry.Height.ToString(CultureInfo.InvariantCulture)
            : "自定义";

        return new SpriteOption(
            sprite,
            sprite.DisplayName,
            type,
            Glyph: string.Empty,
            Thumbnail: LoadThumbnail(_thumbnails.Get(sprite, 32)),
            CanDelete: true,
            RevealDelete: _revealSpriteDelete);
    }

    /// <summary>
    /// Shows the sprite row's delete button without a hover. Only the
    /// <c>settings-window</c> diagnostic sets it: the button is hover-revealed in
    /// the product, and a locked desktop cannot produce a hover, so the
    /// screenshot probe would otherwise have nothing to capture.
    /// </summary>
    internal void RevealSpriteDeleteForDiagnostic()
    {
        _revealSpriteDelete = true;
        RefreshSpriteChoices(Current.Feedback.SpriteId);
    }

    /// <summary>
    /// Navigates to a section by tag (halo / sprite / history / capture /
    /// general / data / about). Only the <c>settings-window</c> diagnostic
    /// calls it: a locked desktop cannot click the radio buttons, and the
    /// screenshot probe needs the data page on screen.
    /// </summary>
    internal void ShowSectionForDiagnostic(string tag) => ShowSection(tag);

    /// <summary>
    /// Task M2-4J: sets one slider from the diagnostics control file and
    /// reports the draft value it produced.
    /// </summary>
    /// <remarks>
    /// The screenshot probe cannot drag a slider on a locked desktop, and the
    /// F-3/F-5/F-10 evidence needs the same four controls the user moves. This
    /// seam therefore assigns the slider's own <see cref="Slider.Value"/>: the
    /// handler, the range conversion, the draft and the sample redraw are all
    /// the shipping ones - only the gesture is supplied.
    /// </remarks>
    /// <param name="name">
    /// intensity / spread / thickness / spriteheight / spritescale / spritescale /
    /// gap / opacity / duration.
    /// </param>
    /// <param name="percent">0-100, as the slider itself takes it.</param>
    internal string SetSliderForDiagnostic(string name, double percent)
    {
        var slider = name.ToLowerInvariant() switch
        {
            "intensity" => HaloIntensitySlider,
            "spread" => HaloSpreadSlider,
            "thickness" => HaloThicknessSlider,
            "spriteheight" or "spritesize" => SpriteHeightSlider,
            "gap" => SpriteGapSlider,
            "opacity" => SpriteOpacitySlider,
            "duration" => DurationSlider,
            _ => null,
        };

        if (slider is null)
        {
            return "slider=unknown:" + name;
        }

        slider.Value = Math.Clamp(percent, slider.Minimum, slider.Maximum);
        FlushPreviewForTests();

        var feedback = Current.Feedback;
        return string.Join(
            " ",
            "slider=" + name.ToLowerInvariant(),
            "percent=" + ((int)Math.Round(slider.Value)).ToString(CultureInfo.InvariantCulture),
            "thicknessPx=" + feedback.HaloThicknessPx.ToString(CultureInfo.InvariantCulture),
            "spreadPx=" + feedback.HaloSpreadPx.ToString(CultureInfo.InvariantCulture),
            "intensityPercent=" + feedback.HaloIntensityPercent.ToString(CultureInfo.InvariantCulture),
            "spritePx=" + feedback.SpriteTargetHeightPx.ToString(CultureInfo.InvariantCulture),
            "gapPx=" + feedback.SpriteGapPx.ToString(CultureInfo.InvariantCulture),
            "opacity=" + feedback.SpriteOpacity.ToString("0.##", CultureInfo.InvariantCulture));
    }

    /// <summary>Task M2-4J: flips the 开机启动 switch through its own handler.</summary>
    internal string SetStartupSwitchForDiagnostic(bool enabled)
    {
        StartupBox.IsChecked = enabled;
        return "startup-switch=" + (StartupBox.IsChecked == true) + " draft=" + Current.App.RunAtStartup;
    }

    /// <summary>Task M2-4J: turns the halo or the sprite on/off through its switch.</summary>
    internal string SetSwitchForDiagnostic(string name, bool enabled)
    {
        switch (name.ToLowerInvariant())
        {
            case "halo":
                HaloToggle.IsChecked = enabled;
                break;
            case "sprite":
                SpriteToggle.IsChecked = enabled;
                break;
            default:
                return "switch=unknown:" + name;
        }

        FlushPreviewForTests();
        return "switch=" + name.ToLowerInvariant() + "=" + enabled;
    }

    /// <summary>Task M2-4J: picks the direction chip the screenshot needs.</summary>
    internal string SetDirectionForDiagnostic(string direction)
    {
        var parsed = SpriteDirectionText.Parse(direction);
        var chip = parsed switch
        {
            SpriteDirection.Up => SpriteDirectionUp,
            SpriteDirection.Left => SpriteDirectionLeft,
            SpriteDirection.Right => SpriteDirectionRight,
            _ => SpriteDirectionDown,
        };

        chip.IsChecked = true;
        OnSpriteDirectionClick(chip, new RoutedEventArgs());
        FlushPreviewForTests();
        return "direction=" + SpriteDirectionText.Format(parsed) + " draft=" + Current.Feedback.SpriteDirection;
    }

    /// <summary>
    /// Task M2-4J F-12: scrolls the 开机启动 row into view and reports where the
    /// switch landed, so the evidence frame contains the control itself.
    /// </summary>
    internal string ShowStartupRowForDiagnostic()
    {
        // BringIntoView alone is asynchronous: the ScrollViewer animates on the
        // next layout pass, so the probe measured the row before it moved. The
        // offset is computed and applied directly instead.
        var target = StartupBox.TransformToAncestor(PageScroll).Transform(new Point(0, 0));
        PageScroll.ScrollToVerticalOffset(
            PageScroll.VerticalOffset + target.Y - (PageScroll.ViewportHeight / 2));
        PageScroll.UpdateLayout();
        UpdateLayout();
        var origin = StartupBox.PointToScreen(new Point(0, 0));
        return "startupSwitch=" + ((int)origin.X) + "," + ((int)origin.Y) + ","
            + ((int)StartupBox.ActualWidth) + "," + ((int)StartupBox.ActualHeight)
            + " checked=" + (StartupBox.IsChecked == true)
            + " offset=" + ((int)PageScroll.VerticalOffset);
    }

    /// <summary>
    /// Task M2-4J F-3: switches the halo scope between the selected text and the
    /// whole window, the mode the band-depth evidence is measured in.
    /// </summary>
    internal string SetHaloScopeForDiagnostic(bool windowScope)
    {
        HaloScopeWindow.IsChecked = windowScope;
        HaloScopeSelection.IsChecked = !windowScope;
        UpdateHaloScopeRows(windowScope);
        UpdateFeedback(feedback => feedback with { HaloAnchor = windowScope ? "window" : "selection" });
        FlushPreviewForTests();
        return "haloScope=" + (windowScope ? "window" : "selection");
    }

    /// <summary>Task M2-4J: chooses the halo style by id (soft / inner / solid).</summary>
    internal string SetHaloStyleForDiagnostic(string styleId)
    {
        SelectHaloStyle(styleId);
        FlushPreviewForTests();
        return "haloStyle=" + Current.Feedback.HaloStyleId;
    }

    /// <summary>Task M2-4J: presses 保存 the way the button does.</summary>
    internal string SaveForDiagnostic()
    {
        var saved = SaveDraft();
        return "save=" + (saved ? "ok" : "failed")
            + " status=" + StatusText.Text.Replace("\n", " ", StringComparison.Ordinal);
    }

    /// <summary>
    /// Task M2-4J: the visible sample's screen rectangle, so the capture script
    /// can crop the evidence to the sample instead of the whole window.
    /// </summary>
    internal string DescribePreviewBoundsForDiagnostic()
    {
        var preview = HaloPreview.Visibility == Visibility.Visible ? HaloPreview : SpritePreview;
        if (!preview.IsVisible)
        {
            return "preview=none";
        }

        try
        {
            var origin = preview.PointToScreen(new Point(0, 0));
            return "preview=" + ((int)origin.X) + "," + ((int)origin.Y) + ","
                + ((int)preview.ActualWidth) + "," + ((int)preview.ActualHeight);
        }
        catch (InvalidOperationException)
        {
            return "preview=none";
        }
    }

    /// <summary>Task M2-4J: the sample's own geometry, for the F-7 evidence.</summary>
    internal string DescribePreviewForDiagnostic()
    {
        var preview = HaloPreview.Visibility == Visibility.Visible ? HaloPreview : SpritePreview;
        var feedback = Current.Feedback;
        return string.Join(
            " ",
            "mode=" + preview.Mode,
            "textBarHeight=" + FeedbackPreview.TextBarHeightDip.ToString("0.##", CultureInfo.InvariantCulture),
            "textBarWidth=" + FeedbackPreview.TextBarWidthDip.ToString("0.##", CultureInfo.InvariantCulture),
            "textBarTop=" + preview.LastTextBar.Top.ToString("0.##", CultureInfo.InvariantCulture),
            "textBarLeft=" + preview.LastTextBar.Left.ToString("0.##", CultureInfo.InvariantCulture),
            "selection=" + preview.LastSelection.Left + "," + preview.LastSelection.Top + ","
                + preview.LastSelection.Width + "," + preview.LastSelection.Height,
            "spriteBox=" + (preview.LastSpriteBox.IsEmpty
                ? "none"
                : preview.LastSpriteBox.Left.ToString("0.##", CultureInfo.InvariantCulture) + ","
                    + preview.LastSpriteBox.Top.ToString("0.##", CultureInfo.InvariantCulture) + ","
                    + preview.LastSpriteBox.Width.ToString("0.##", CultureInfo.InvariantCulture) + ","
                    + preview.LastSpriteBox.Height.ToString("0.##", CultureInfo.InvariantCulture)),
            "spriteScaled=" + preview.LastSpriteWasScaled,
            "spritePx=" + feedback.SpriteTargetHeightPx.ToString(CultureInfo.InvariantCulture),
            "bandCount=" + preview.LastHaloBands.Count.ToString(CultureInfo.InvariantCulture),
            "renderCount=" + preview.RenderCount.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// H-9: shows the accent row's inline pencil without a hover, and reports
    /// the screen rectangle it occupies. Only the <c>settings-window</c>
    /// diagnostic sets it — the pencil is hover-revealed in the product and a
    /// locked desktop cannot produce a hover, so the probe would otherwise
    /// capture a row with no pencil in it. The XAML, the style and the button
    /// itself are the shipping ones; only the trigger is explicit.
    /// </summary>
    internal string RevealAccentPencilForDiagnostic(bool visible)
    {
        if (_accentPencils.Count == 0)
        {
            return "pencil=missing";
        }

        // K-4: the wheel pencil is gone; the diagnostic reveals the first slot
        // pencil instead, which is now the row's representative pencil.
        _accentPencils[0].Opacity = visible ? 1 : 0;
        return ReportAccentPencilForDiagnostic();
    }

    /// <summary>
    /// H-9 / K-4: reads back the first accent slot pencil's live opacity and
    /// screen rectangle without touching either. The probe uses it to prove a
    /// real pointer hover (not a flag) is what turns the pencil on: it moves
    /// the cursor onto the row, then reads 1 here; off, then 0.
    /// </summary>
    internal string ReportAccentPencilForDiagnostic()
    {
        if (_accentPencils.Count == 0)
        {
            return "pencil=missing";
        }

        var pencil = _accentPencils[0];
        var origin = pencil.PointToScreen(new Point(0, 0));
        return string.Join(
            " ",
            "pencil=" + AutomationProperties.GetAutomationId(pencil),
            "opacity=" + pencil.Opacity.ToString("0.##", CultureInfo.InvariantCulture),
            "rowMouseOver=" + AccentSwatchesPanel.IsMouseOver,
            "x=" + ((int)Math.Round(origin.X)).ToString(CultureInfo.InvariantCulture),
            "y=" + ((int)Math.Round(origin.Y)).ToString(CultureInfo.InvariantCulture),
            "width=" + ((int)Math.Round(pencil.ActualWidth)).ToString(CultureInfo.InvariantCulture),
            "height=" + ((int)Math.Round(pencil.ActualHeight)).ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// H-8: selects one row in the embedded history panel and scrolls it into
    /// view. Only the <c>settings-window</c> diagnostic calls it: the probe
    /// cannot click a row on a locked desktop, and the detail pane (image
    /// metadata, link, file list) is what the screenshot is meant to show.
    /// </summary>
    internal string SelectHistoryRowForDiagnostic(int index)
    {
        if (_historyPanel is null)
        {
            return "panel=missing";
        }

        _historyPanel.Refresh();
        if (index < 0 || index >= _historyPanel.Items.Count)
        {
            return "rows=" + _historyPanel.Items.Count.ToString(CultureInfo.InvariantCulture) + " selected=-1";
        }

        _historyPanel.SelectedIndex = index;
        HistoryPanelEmbedded.ScrollRowIntoView(index);
        return "rows=" + _historyPanel.Items.Count.ToString(CultureInfo.InvariantCulture)
            + " selected=" + index.ToString(CultureInfo.InvariantCulture)
            + " detailKind=" + _historyPanel.Detail.Kind.ToString();
    }

    /// <summary>
    /// H-8: brings the embedded history panel into view and reports its screen
    /// rectangle so the probe can scroll it fully on screen (the panel is taller
    /// than the space under the settings card at this window size).
    /// </summary>
    internal string BringHistoryPanelIntoViewForDiagnostic()
    {
        HistoryPanelEmbedded.BringIntoView();
        PageScroll.UpdateLayout();

        var origin = HistoryPanelEmbedded.PointToScreen(new Point(0, 0));
        var dock = PreviewDock.PointToScreen(new Point(0, 0));
        return string.Join(
            " ",
            "offset=" + PageScroll.VerticalOffset.ToString("0.#", CultureInfo.InvariantCulture),
            "scrollable=" + PageScroll.ScrollableHeight.ToString("0.#", CultureInfo.InvariantCulture),
            "viewport=" + PageScroll.ViewportHeight.ToString("0.#", CultureInfo.InvariantCulture),
            "dockY=" + ((int)Math.Round(dock.Y)).ToString(CultureInfo.InvariantCulture),
            "panelX=" + ((int)Math.Round(origin.X)).ToString(CultureInfo.InvariantCulture),
            "panelY=" + ((int)Math.Round(origin.Y)).ToString(CultureInfo.InvariantCulture),
            "panelWidth=" + ((int)Math.Round(HistoryPanelEmbedded.ActualWidth)).ToString(CultureInfo.InvariantCulture),
            "panelHeight=" + ((int)Math.Round(HistoryPanelEmbedded.ActualHeight)).ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>H-8: forwards the embedded panel's detail-pane reading.</summary>
    internal string DescribeHistoryDetailForDiagnostic() => HistoryPanelEmbedded.DescribeDetailForDiagnostic();

    /// <summary>H-8: forwards the embedded panel's action-column geometry.</summary>
    internal string DescribeHistoryLayoutForDiagnostic() =>
        HistoryPanelEmbedded.DescribeLayoutForDiagnostic()
        + " windowWidth=" + ((int)Math.Round(ActualWidth)).ToString(CultureInfo.InvariantCulture)
        + " pageViewport=" + ((int)Math.Round(PageScroll.ViewportWidth)).ToString(CultureInfo.InvariantCulture)
        + " pageExtent=" + ((int)Math.Round(PageScroll.ExtentWidth)).ToString(CultureInfo.InvariantCulture)
        + " scrollBar=" + PageScroll.VerticalScrollBarVisibility
        + " historyWidth=" + ((int)Math.Round(HistorySection.ActualWidth)).ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// H-6: scrolls the settings page and reports what moved. Only the
    /// <c>settings-window</c> diagnostic calls it: the "preview stays put while
    /// the settings scroll" claim is about two screen rectangles, so the probe
    /// reads them back instead of eyeballing a screenshot.
    /// </summary>
    internal string ScrollPageForDiagnostic(double offset)
    {
        PageScroll.ScrollToVerticalOffset(offset);
        PageScroll.UpdateLayout();

        var dock = PreviewDock.PointToScreen(new Point(0, 0));

        // H-6: both samples share one cell and only the current page's is
        // visible, so the probe has to read the visible one - reading
        // HaloPreview on the 精灵 page would report a collapsed 0x0.
        // A collapsed element has no layout slot, so its screen point is not a
        // measurement: report the dock's instead and let preview=none /
        // previewVisible=false say why.
        var visible =
            HaloPreview.Visibility == Visibility.Visible ? HaloPreview
            : SpritePreview.Visibility == Visibility.Visible ? SpritePreview
            : null;
        var preview = visible?.PointToScreen(new Point(0, 0)) ?? dock;
        return string.Join(
            " ",
            "requested=" + offset.ToString("0.#", CultureInfo.InvariantCulture),
            "offset=" + PageScroll.VerticalOffset.ToString("0.#", CultureInfo.InvariantCulture),
            "scrollable=" + PageScroll.ScrollableHeight.ToString("0.#", CultureInfo.InvariantCulture),
            "dockY=" + ((int)Math.Round(dock.Y)).ToString(CultureInfo.InvariantCulture),
            "preview=" + (visible is null ? "none" : ReferenceEquals(visible, HaloPreview) ? "halo" : "sprite"),
            "previewVisible=" + (visible is null ? "false" : "true"),
            "previewX=" + ((int)Math.Round(preview.X)).ToString(CultureInfo.InvariantCulture),
            "previewY=" + ((int)Math.Round(preview.Y)).ToString(CultureInfo.InvariantCulture),
            "previewWidth=" + (visible is null ? "0" : ((int)Math.Round(visible.ActualWidth)).ToString(CultureInfo.InvariantCulture)),
            "previewHeight=" + (visible is null ? "0" : ((int)Math.Round(visible.ActualHeight)).ToString(CultureInfo.InvariantCulture)));
    }

    /// <summary>
    /// Builds the delete-all confirmation question from the live inventory.
    /// Only the <c>settings-window</c> diagnostic calls it so the screenshot
    /// probe can show the real dialog text with the total count and size.
    /// </summary>
    internal string BuildDiagnosticsDeleteAllQuestionForDiagnostic()
    {
        var diagnosticsDir = string.IsNullOrEmpty(_dataRoot) ? null : Path.Combine(_dataRoot, "diagnostics");
        var logsDir = string.IsNullOrEmpty(_dataRoot) ? null : Path.Combine(_dataRoot, "logs");
        if (diagnosticsDir is null || logsDir is null)
        {
            return "暂无诊断数据";
        }

        var items = DiagnosticsInventory.Scan(diagnosticsDir, logsDir);
        if (items.Count == 0)
        {
            return "暂无诊断数据";
        }

        long total = 0;
        foreach (var item in items)
        {
            total += item.Bytes;
        }

        return DiagnosticsDeleteAllQuestion(items.Count, FormatSize(total));
    }

    /// <summary>
    /// Shows the real delete-all confirmation dialog and reports the answer.
    /// Only the <c>settings-window</c> diagnostic calls it; the dialog closes
    /// with the diagnostic's shutdown, so a locked desktop (which cannot
    /// click) still yields the screenshot and an answered=False probe line.
    /// </summary>
    internal bool ShowDiagnosticsConfirmForDiagnostic(string question)
    {
        return ConfirmDialog.Ask(
            this,
            title: "删除诊断数据",
            message: question,
            confirmText: "全部删除",
            cancelText: "取消",
            danger: true);
    }

    /// <summary>
    /// Brings the diagnostics retention row (自动清理 switch and the four
    /// numbers) into view and reports the toggle's state. Only the
    /// <c>settings-window</c> diagnostic calls it: a locked desktop cannot
    /// scroll, and the screenshot probe needs the retention row on screen.
    /// </summary>
    internal string ScrollDiagnosticsRetentionForDiagnostic()
    {
        DiagnosticsRetentionToggle.BringIntoView();
        // BringIntoView stops as soon as the element is at the container's
        // edge; nudge the page ScrollViewer down so the whole row (switch and
        // four numbers) is on screen for the screenshot probe.
        if (PageScroll.VerticalOffset + PageScroll.ViewportHeight < PageScroll.ScrollableHeight)
        {
            PageScroll.ScrollToVerticalOffset(PageScroll.ScrollableHeight);
        }
        return "toggle=" + (DiagnosticsRetentionToggle.IsChecked == true ? "on" : "off")
            + " enabled=" + DiagnosticsRetentionToggle.IsEnabled
            + " dumpAge=" + DiagnosticsDumpAgeBox.Text
            + " dumpCount=" + DiagnosticsDumpCountBox.Text
            + " logAge=" + DiagnosticsLogAgeBox.Text
            + " logCount=" + DiagnosticsLogCountBox.Text
            + " inputsEnabled=" + DiagnosticsDumpAgeBox.IsEnabled;
    }

    /// <summary>
    /// Applies an accent without going through the draft, and reports what the
    /// resource lookup actually resolves to afterwards.
    /// </summary>
    /// <remarks>
    /// The <c>settings-window</c> diagnostic calls this after a preset click to
    /// prove the switch reached the controls. A screenshot alone cannot tell
    /// "the brush moved" from "the screenshot is of the old build", and the two
    /// brush instances involved (CsAccent / CsAccentSoft) are shared by every
    /// consumer, so reading their Color back is the actual assertion.
    /// </remarks>
    internal string ApplyAccentForDiagnostic(string? hex)
    {
        ApplyAccent(hex);

        var accent = Application.Current?.Resources["CsAccent"] as SolidColorBrush;
        var soft = Application.Current?.Resources["CsAccentSoft"] as SolidColorBrush;
        var windowAccent = TryFindResource("CsAccent") as SolidColorBrush;

        return string.Join(
            " ",
            "requested=" + hex,
            "app.CsAccent=" + Describe(accent),
            "app.CsAccentSoft=" + Describe(soft),
            "window.CsAccent=" + Describe(windowAccent),
            "window.CsAccentColor=" + (TryFindResource("CsAccentColor") is Color color
                ? color.ToString(System.Globalization.CultureInfo.InvariantCulture)
                : "null"));

        static string Describe(SolidColorBrush? brush) =>
            brush is null ? "null" : brush.Color.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    private static ImageSource? LoadThumbnail(byte[]? png)
    {
        if (png is null || png.Length == 0)
        {
            return null;
        }

        try
        {
            using var stream = new MemoryStream(png, writable: false);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception error) when (error is IOException or NotSupportedException)
        {
            return null;
        }
    }

    private void OnSpriteChoiceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || _draft is null || SpriteChoice.SelectedValue is not string id)
        {
            return;
        }

        UpdateFeedback(feedback => feedback with { SpriteId = id });
    }

    private void OnSpriteDeleteClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;

        if (_draft is null || sender is not FrameworkElement { Tag: SpriteOption option })
        {
            return;
        }

        if (!option.CanDelete)
        {
            _ =  "内置精灵不能删除。";
            return;
        }

        if (_deleteSprite is null)
        {
            _ =  "这个版本不能删除精灵。";
            return;
        }

        DeleteSprite(option.Id, option.Name);
    }

    /// <summary>
    /// Asks the user, then deletes one custom sprite.
    /// </summary>
    /// <remarks>
    /// Split out of the click handler so the confirmation path can be driven by
    /// tests without a rendered row: everything below the tag lookup lives here.
    /// Returns false when the user backed out, in which case nothing is touched.
    /// </remarks>
    internal bool DeleteSprite(string id, string name)
    {
        if (_deleteSprite is null || !ConfirmSpriteDelete(name))
        {
            return false;
        }

        var selectedId = Current.Feedback.SpriteId;
        var result = _deleteSprite(id, selectedId);
        if (!result.Deleted)
        {
            _ =  result.Reason switch
            {
                "builtin-not-deletable" => "内置精灵不能删除。",
                "not-found" => "这个精灵已经不在了。",
                _ => "删除没有成功（" + (result.Reason ?? "unknown") + "）。",
            };
            return false;
        }

        _thumbnails.Clear();
        var wasSelected = result.WasSelected
            || string.Equals(id, selectedId, StringComparison.OrdinalIgnoreCase);

        if (wasSelected)
        {
            UpdateFeedback(feedback => feedback with { SpriteId = SettingsDefaults.DefaultSpriteId });
        }

        _loading = true;
        try
        {
            RefreshSpriteChoices(Current.Feedback.SpriteId);
        }
        finally
        {
            _loading = false;
        }

        _ =  wasSelected
            ? "已删除，当前精灵回到默认表情。"
            : "已删除这个自定义精灵。若要恢复，请重新上传图片。";
        return true;
    }

    /// <summary>
    /// Puts the delete question to the user. Tests replace it through
    /// <see cref="SpriteDeleteConfirmOverride"/> so they never open a window.
    /// </summary>
    internal bool ConfirmSpriteDelete(string name)
    {
        if (SpriteDeleteConfirmOverride is not null)
        {
            return SpriteDeleteConfirmOverride(name);
        }

        return ConfirmDialog.Ask(
            this,
            title: "删除精灵",
            message: SpriteDeleteQuestion(name),
            confirmText: "删除",
            cancelText: "取消",
            danger: true);
    }

    /// <summary>The wording of the delete prompt, so a test can pin it.</summary>
    internal static string SpriteDeleteQuestion(string name)
        => "删除「" + name + "」后无法恢复，确定删除吗？";

    /// <summary>Test seam for the delete confirmation; null in the product.</summary>
    internal Func<string, bool>? SpriteDeleteConfirmOverride { get; set; }

    /// <summary>
    /// Test/diagnostic seam for the upload dialog (task M2-4I J-5): returning a
    /// path imports that file without the OpenFileDialog; returning null
    /// behaves as a cancelled dialog. Null in the product.
    /// </summary>
    internal Func<string>? UploadDialogOverride { get; set; }

    private void OnSpriteUploadClick(object sender, RoutedEventArgs e)
    {
        if (_importSprite is null || _draft is null)
        {
            return;
        }

        string? fileName;
        if (UploadDialogOverride is not null)
        {
            fileName = UploadDialogOverride();
            if (fileName is null)
            {
                return;
            }
        }
        else
        {
            var dialog = new OpenFileDialog
            {
                Title = "选择精灵图片",
                Filter = "图片 (*.png;*.jpg;*.jpeg;*.gif;*.webp)|*.png;*.jpg;*.jpeg;*.gif;*.webp|所有文件 (*.*)|*.*",
                CheckFileExists = true,
            };

            if (dialog.ShowDialog(this) != true)
            {
                return;
            }

            fileName = dialog.FileName;
        }

        var result = _importSprite(fileName);

        if (result is { IsAccepted: true, Sprite: { } sprite })
        {
            _thumbnails.Clear();
            _loading = true;
            try
            {
                RefreshSpriteChoices(sprite.Id);
            }
            finally
            {
                _loading = false;
            }

            UpdateFeedback(feedback => feedback with { SpriteId = sprite.Id });
            SchedulePreviewPlay();

            // J-5: a picture with no transparent pixel still imports, and the
            // status bar mentions it once - the checkerboard under the sample
            // would otherwise read as a printed pattern on the sprite. Set
            // AFTER UpdateFeedback: UpdateDraft's UpdateStatus would otherwise
            // overwrite the message with the dirty indicator.
            var message = result.Reused
                ? "这张图已经在库里，直接复用了它。"
                : "已导入：" + sprite.DisplayName;
            if (result.Warning == "no-alpha")
            {
                message += " 这张图片没有透明区域，棋盘格会被当成图案显示。";
            }
            StatusText.Text = message;
            return;
        }

        StatusText.Text = "没有导入：" + DescribeRejection(result.Reason);
    }

    /// <summary>Turns an import rejection code into something a person can act on.</summary>
    internal static string DescribeRejection(string? reason)
    {
        var code = reason ?? "unknown";
        var colon = code.IndexOf(':', StringComparison.Ordinal);
        var head = colon < 0 ? code : code[..colon];

        return head switch
        {
            "source-missing" => "找不到这个文件。",
            "source-unreadable" => "这个文件读不出来。",
            "source-empty" => "这个文件是空的。",
            "file-too-large" => "文件超过 10 MB 了。",
            "decode-failed" => "这不是一张能识别的图片。",
            "decode-empty" => "这张图里没有可显示的像素。",
            "side-too-large" => "图片的边长超过 4096 像素了。",
            _ => "导入没有成功（" + code + "）。",
        };
    }

    // -------------------------------------------------------------- accent

    /// <summary>
    /// K-4: the six swatches are editable slots, so their colours live here and
    /// persist through <c>app.accentSlots</c>; the palette presets are only the
    /// defaults a fresh profile starts from.
    /// </summary>
    private readonly Button[] _accentSlotButtons = new Button[AccentPalette.Presets.Count];
    private readonly Border[] _accentSlotFills = new Border[AccentPalette.Presets.Count];
    private readonly uint[] _accentSlotColors = new uint[AccentPalette.Presets.Count];

    private void BuildAccentSwatches()
    {
        AccentSwatchesPanel.Children.Clear();
        _accentPencils.Clear();

        for (var index = 0; index < AccentPalette.Presets.Count; index++)
        {
            var argb = AccentPalette.Presets[index];
            var fill = new Border
            {
                Width = 24,
                Height = 24,
                CornerRadius = new CornerRadius(12),
                Background = new SolidColorBrush(ToColor(argb)),
                BorderBrush = Brushes.Transparent,
                BorderThickness = new Thickness(2),
            };

            // K-4: the per-slot pencil, visually the very pencil the halo slots
            // use - same 20×20 hit area over a 10×10 glyph in the slot's
            // top-right corner, same transparent-until-hovered reveal.
            var pencilId = "accent-edit-" + index.ToString(CultureInfo.InvariantCulture);
            var accentPencilGlyph = new TextBlock
            {
                Text = "✎",
                FontSize = 7,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            accentPencilGlyph.SetResourceReference(TextBlock.ForegroundProperty, "CsTextSecondary");
            var accentPencilBox = new Border
            {
                Width = 10,
                Height = 10,
                CornerRadius = new CornerRadius(3),
                Child = accentPencilGlyph,
            };
            accentPencilBox.SetResourceReference(Border.BackgroundProperty, "CsFillStrong");

            var pencil = new Button
            {
                Width = 20,
                Height = 20,
                MinWidth = 20,
                MinHeight = 20,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Padding = new Thickness(0),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Style = (Style)FindResource("CsPencilButton"),
                Tag = pencilId,
                Focusable = true,
                IsTabStop = true,
                Opacity = 0,
                ToolTip = "编辑这个颜色",
                Content = accentPencilBox,
            };

            AutomationProperties.SetAutomationId(pencil, pencilId);
            AutomationProperties.SetName(pencil, "编辑主题色 第" + (index + 1).ToString(CultureInfo.InvariantCulture) + "位");
            AutomationProperties.SetHelpText(pencil, "打开取色窗口，修改这一格的颜色");

            var content = new Grid { Width = 32, Height = 32 };
            content.Children.Add(fill);
            content.Children.Add(pencil);

            var button = new Button
            {
                Width = 32,
                Height = 32,
                Margin = new Thickness(0, 0, 4, 0),
                Style = (Style)FindResource("CsSlotButton"),
                Tag = index,
                Content = content,
                ToolTip = AccentPalette.PresetNames[index],
            };

            AutomationProperties.SetAutomationId(button, "accent-" + index.ToString(CultureInfo.InvariantCulture));
            AutomationProperties.SetName(button, "主题色 " + AccentPalette.PresetNames[index]);
            button.Click += OnAccentSlotClick;
            button.Click += (_, _) => SchedulePreviewPlay();
            pencil.Click += OnAccentSlotEditClick;
            pencil.Click += (_, _) => SchedulePreviewPlay();
            _accentSlotButtons[index] = button;
            _accentSlotFills[index] = fill;
            _accentPencils.Add(pencil);

            // Opacity rather than Visibility, for the same reason as the halo
            // pencils: a transparent pencil stays reachable with the keyboard.
            void SyncPencil() => pencil.Opacity = button.IsKeyboardFocusWithin ? 1 : 0;

            button.MouseEnter += (_, _) => pencil.Opacity = 1;
            button.MouseLeave += (_, _) => SyncPencil();
            button.IsKeyboardFocusWithinChanged += (_, _) => SyncPencil();
            pencil.GotKeyboardFocus += (_, _) => pencil.Opacity = 1;
            pencil.LostKeyboardFocus += (_, _) => SyncPencil();

            AccentSwatchesPanel.Children.Add(button);
        }

        var customFill = new Border
        {
            Width = 24,
            Height = 24,
            CornerRadius = new CornerRadius(12),
            Background = new ImageBrush(ColorWheel.RenderThumbnail(48)),
            BorderBrush = Brushes.Transparent,
            BorderThickness = new Thickness(2),
        };

        // The wheel alone: clicking it picks a custom colour that belongs to no
        // slot, so no slot shows a ring. It carries no pencil of its own - the
        // six slot pencils are the only edit entries (K-4 point 5).
        var custom = new Button
        {
            Width = 32,
            Height = 32,
            Margin = new Thickness(4, 0, 0, 0),
            Style = (Style)FindResource("CsSlotButton"),
            Tag = "custom",
            Content = customFill,
            ToolTip = "自定义主题色…",
        };

        AutomationProperties.SetAutomationId(custom, "accent-custom");
        AutomationProperties.SetName(custom, "自定义主题色");
        custom.Click += OnAccentCustomClick;
        custom.Click += (_, _) => SchedulePreviewPlay();
        AccentSwatchesPanel.Children.Add(custom);
    }

    /// <summary>Loads the six slots and the applied index from the settings (K-4).</summary>
    private void LoadAccentSlots(AppSettings app)
    {
        var stored = app.AccentSlots;
        var parts = stored is null ? [] : stored.Split('|');

        for (var index = 0; index < _accentSlotColors.Length; index++)
        {
            var hex = index < parts.Length ? parts[index] : AccentPalette.ToHex(AccentPalette.Presets[index]);
            _accentSlotColors[index] = AccentPalette.ParseOrDefault(hex);
            _accentSlotFills[index].Background = new SolidColorBrush(ToColor(_accentSlotColors[index]));
        }

        UpdateAccentSelection(app.AccentSlotIndex);
    }

    /// <summary>A slot's colour changed in place: repaint only that swatch (K-4).</summary>
    private void RepaintAccentSlot(int index)
    {
        _accentSlotFills[index].Background = new SolidColorBrush(ToColor(_accentSlotColors[index]));
    }

    /// <summary>Clicking a slot applies its current colour and marks it the source (K-4).</summary>
    private void OnAccentSlotClick(object sender, RoutedEventArgs e)
    {
        if (_loading || _draft is null || sender is not FrameworkElement { Tag: int index })
        {
            return;
        }

        e.Handled = true;

        var hex = AccentPalette.ToHex(_accentSlotColors[index]);
        var current = Current;
        UpdateDraft(current with
        {
            App = current.App with { AccentColor = hex, AccentSlotIndex = index },
        });
        ApplyAccent(hex);
        UpdateAccentSelection(index);
    }

    /// <summary>Clicking the wheel picks a custom colour that belongs to no slot (K-4).</summary>
    private void OnAccentCustomClick(object sender, RoutedEventArgs e)
    {
        if (_loading || _draft is null)
        {
            return;
        }

        e.Handled = true;

        var start = AccentPalette.ParseOrDefault(Current.App.AccentColor);
        if (PickColor(start, slotIndex: null) is not { } chosen)
        {
            return;
        }

        ApplyCustomAccent(chosen);
    }

    /// <summary>The slot's pencil: the picker starts at the slot's own colour, not the applied one (K-4).</summary>
    private void OnAccentSlotEditClick(object sender, RoutedEventArgs e)
    {
        if (_loading || _draft is null || sender is not FrameworkElement { Tag: string tag }
            || !tag.StartsWith("accent-edit-", StringComparison.Ordinal)
            || !int.TryParse(tag["accent-edit-".Length..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var index)
            || index < 0
            || index >= _accentSlotColors.Length)
        {
            return;
        }

        e.Handled = true;

        if (PickColor(_accentSlotColors[index], slotIndex: index) is not { } chosen)
        {
            return;
        }

        _accentSlotColors[index] = chosen | 0xFF000000u;
        RepaintAccentSlot(index);

        var hex = AccentPalette.ToHex(_accentSlotColors[index]);
        var current = Current;
        UpdateDraft(current with
        {
            App = current.App with
            {
                AccentColor = hex,
                AccentSlots = SerializeAccentSlots(),
                AccentSlotIndex = index,
            },
        });
        ApplyAccent(hex);
        UpdateAccentSelection(index);
    }

    private string SerializeAccentSlots()
    {
        var hexes = new string[_accentSlotColors.Length];
        for (var index = 0; index < _accentSlotColors.Length; index++)
        {
            hexes[index] = AccentPalette.ToHex(_accentSlotColors[index]);
        }

        return string.Join("|", hexes);
    }

    /// <summary>The wheel's custom colour: applied at once, owned by no slot (K-4).</summary>
    private void ApplyCustomAccent(uint chosen)
    {
        var hex = AccentPalette.ToHex(chosen);
        var current = Current;
        UpdateDraft(current with
        {
            App = current.App with { AccentColor = hex, AccentSlotIndex = -1 },
        });
        ApplyAccent(hex);
        UpdateAccentSelection(-1);
    }

    /// <summary>
    /// The selection ring follows the persisted slot index (K-4): the slot the
    /// accent came from, and no ring at all for a custom colour.
    /// </summary>
    private void UpdateAccentSelection(int index)
    {
        for (var slot = 0; slot < _accentSlotFills.Length; slot++)
        {
            if (slot == index)
            {
                _accentSlotFills[slot].SetResourceReference(Border.BorderBrushProperty, "CsTextPrimary");
            }
            else
            {
                _accentSlotFills[slot].ClearValue(Border.BorderBrushProperty);
                _accentSlotFills[slot].BorderBrush = Brushes.Transparent;
            }
        }
    }

    /// <summary>The applied accent's slot, looked up in the six editable slots (K-4).</summary>
    private static int SlotIndexOf(AppSettings app, string? hex)
    {
        var accent = AccentPalette.ToHex(AccentPalette.ParseOrDefault(hex));
        var parts = app.AccentSlots is null ? [] : app.AccentSlots.Split('|');
        for (var index = 0; index < parts.Length; index++)
        {
            if (string.Equals(
                    AccentPalette.ToHex(AccentPalette.ParseOrDefault(parts[index])),
                    accent,
                    StringComparison.Ordinal))
            {
                return index;
            }
        }

        return -1;
    }

    private void OnThemeStyleChanged(object sender, RoutedEventArgs e)
    {
        if (_loading || _draft is null || sender is not FrameworkElement { Tag: string styleTag })
        {
            return;
        }

        var current = _draft.Current;
        var style = ThemeManager.NormalizeStyle(styleTag);
        var mode = ThemeManager.NormalizeMode(current.App.ThemeMode);
        var nextAccent = ThemeManager.DefaultAccentFor(style, mode);
        var matchingSlot = SlotIndexOf(current.App, nextAccent);

        UpdateDraft(current with
        {
            App = current.App with
            {
                ThemeStyle = style,
                AccentColor = nextAccent,
                AccentSlotIndex = matchingSlot,
            },
        });
        ThemeManager.Apply(style, mode, nextAccent);
        UpdateAccentSelection(matchingSlot);
    }

    private void OnThemeModeChanged(object sender, RoutedEventArgs e)
    {
        if (_loading || _draft is null || sender is not FrameworkElement { Tag: string modeTag })
        {
            return;
        }

        var current = _draft.Current;
        var style = ThemeManager.NormalizeStyle(current.App.ThemeStyle);
        var mode = ThemeManager.NormalizeMode(modeTag);

        UpdateDraft(current with
        {
            App = current.App with
            {
                ThemeMode = mode,
            },
        });
        ThemeManager.Apply(style, mode, current.App.AccentColor);
    }

    private void ApplyAccent(string? hex)
    {
        var style = _draft?.Current.App.ThemeStyle ?? ThemeManager.StyleMica;
        var mode = _draft?.Current.App.ThemeMode ?? ThemeManager.ModeLight;
        ThemeManager.Apply(style, mode, hex);
    }

    /// <summary>Replaces the accent brushes in a dictionary and everything it merges.</summary>
    private static void SwapAccentBrushes(ResourceDictionary target, Color accent, Color soft)
    {
        if (target.Contains("CsAccentColor"))
        {
            target["CsAccentColor"] = accent;
        }

        if (target.Contains("CsAccentSoftColor"))
        {
            target["CsAccentSoftColor"] = soft;
        }

        if (target.Contains("CsAccent"))
        {
            target["CsAccent"] = new SolidColorBrush(accent);
        }

        if (target.Contains("CsAccentSoft"))
        {
            target["CsAccentSoft"] = new SolidColorBrush(soft);
        }

        if (target.Contains("CsAccentBorder"))
        {
            target["CsAccentBorder"] = new SolidColorBrush(Color.FromArgb(0x40, accent.R, accent.G, accent.B));
        }

        // The two aliases in Tokens.xaml (RowSelectedBrush, AccentBrush) are
        // separate frozen instances for the same reason, so they need the same
        // treatment. Missing them was why the sidebar's selected pill stayed
        // coral after everything else had turned.
        if (target.Contains("RowSelectedBrush"))
        {
            target["RowSelectedBrush"] = new SolidColorBrush(soft);
        }

        if (target.Contains("AccentBrush"))
        {
            target["AccentBrush"] = new SolidColorBrush(accent);
        }

        foreach (var merged in target.MergedDictionaries)
        {
            SwapAccentBrushes(merged, accent, soft);
        }
    }

    // --------------------------------------------------------------- close

    private void OnCloseClick(object sender, RoutedEventArgs e) => RequestCloseWithPolicy();

    private void OnMinimizeClick(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        if (_draft is null)
        {
            return;
        }

        if (_draft.IsDirty)
        {
            DiscardDraft();
            return;
        }

        CloseWindow();
    }

    private void OnSaveClick(object sender, RoutedEventArgs e) => SaveDraft();

    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (HandleHotKeyRecording(e))
        {
            return;
        }

        if (e.Key == Key.S && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            e.Handled = true;
            SaveDraft();
            return;
        }

        if (e.Key != Key.Escape)
        {
            return;
        }

        e.Handled = true;
        if (_draft?.IsDirty == true)
        {
            DiscardDraft();
        }
        else
        {
            RequestCloseWithPolicy();
        }
    }

    private void OnTitleBarDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left)
        {
            return;
        }

        try
        {
            DragMove();
        }
        catch (InvalidOperationException)
        {
            // The button was released before DragMove started; nothing to drag.
        }
    }

    // ----------------------------------------------------------- data/about

    private void OnOpenDataFolderClick(object sender, RoutedEventArgs e) => OpenFolder(_dataRoot);

    private void OnOpenLogFolderClick(object sender, RoutedEventArgs e) =>
        OpenFolder(string.IsNullOrEmpty(_dataRoot) ? null : Path.Combine(_dataRoot, "logs"));

    private static void OpenFolder(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", "\"" + path + "\"")
            {
                UseShellExecute = true,
            });
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException)
        {
            // Explorer is unavailable in this session; the path is still shown.
        }
    }

    private void OnClearHistoryClick(object sender, RoutedEventArgs e)
    {
        _clearHistory?.Invoke();
        UpdateDataUsage();
        DataUsageText.Text += "（历史已清空）";
    }

    // ------------------------------------------------- diagnostics (M2-4D §4.6)

    /// <summary>
    /// Test seam over the delete-all confirm dialog: receives the count and
    /// total size question, answers yes/no. Null opens the real dialog.
    /// </summary>
    internal Func<int, string, bool>? DiagnosticsDeleteConfirmOverride { get; set; }

    /// <summary>
    /// Fills the diagnostics list and the retention controls from disk and the
    /// given settings. Read-only over the two roots; never opens file content.
    /// </summary>
    public void RefreshDiagnostics(ClipSpriteSettings settings)
    {
        var d = settings.Diagnostics;
        DiagnosticsRetentionToggle.IsChecked = d.RetentionEnabled;
        SetDiagnosticsNumber(DiagnosticsDumpAgeBox, d.DumpMaxAgeDays);
        SetDiagnosticsNumber(DiagnosticsDumpCountBox, d.DumpMaxCount);
        SetDiagnosticsNumber(DiagnosticsLogAgeBox, d.LogMaxAgeDays);
        SetDiagnosticsNumber(DiagnosticsLogCountBox, d.LogMaxCount);
        SetDiagnosticsRetentionInputsEnabled(d.RetentionEnabled);
        RefreshDiagnosticsList();
    }

    /// <summary>Re-scans the two roots and rebuilds the file list.</summary>
    public void RefreshDiagnosticsList()
    {
        DiagnosticsList.Items.Clear();

        var diagnosticsDir = string.IsNullOrEmpty(_dataRoot)
            ? null
            : Path.Combine(_dataRoot, "diagnostics");
        var logsDir = string.IsNullOrEmpty(_dataRoot)
            ? null
            : Path.Combine(_dataRoot, "logs");

        IReadOnlyList<DiagnosticsFileInfo> items;
        try
        {
            items = DiagnosticsInventory.Scan(diagnosticsDir ?? string.Empty, logsDir ?? string.Empty);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            DiagnosticsSummaryText.Text = "无法读取诊断数据";
            return;
        }

        if (items.Count == 0)
        {
            DiagnosticsSummaryText.Text = "暂无诊断数据";
            DiagnosticsDeleteAllButton.IsEnabled = false;
            return;
        }

        long total = 0;
        foreach (var item in items)
        {
            total += item.Bytes;
            DiagnosticsList.Items.Add(new DiagnosticsRow(
                item.FullPath,
                item.FileName,
                FormatSize(item.Bytes),
                item.LastWriteUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                item.Kind switch
                {
                    DiagnosticsFileKind.CrashDump => "转储",
                    DiagnosticsFileKind.Log => "日志",
                    DiagnosticsFileKind.Stall => "卡死记录",
                    _ => "其他",
                }));
        }

        DiagnosticsSummaryText.Text =
            "共 " + items.Count.ToString(CultureInfo.InvariantCulture)
            + " 份 · 合计 " + FormatSize(total);
        DiagnosticsDeleteAllButton.IsEnabled = true;
    }

    /// <summary>The delete-all question, as a pure function for tests.</summary>
    internal static string DiagnosticsDeleteAllQuestion(int count, string totalSize)
        => "确定删除全部 " + count.ToString(CultureInfo.InvariantCulture)
           + " 份诊断数据（合计 " + totalSize + "）吗？此操作不可恢复。";

    private static void SetDiagnosticsNumber(TextBox box, int value)
    {
        box.Text = value.ToString(CultureInfo.InvariantCulture);
    }

    private void SetDiagnosticsRetentionInputsEnabled(bool enabled)
    {
        DiagnosticsDumpAgeBox.IsEnabled = enabled;
        DiagnosticsDumpCountBox.IsEnabled = enabled;
        DiagnosticsLogAgeBox.IsEnabled = enabled;
        DiagnosticsLogCountBox.IsEnabled = enabled;
    }

    private bool TryCollectDiagnosticsNumbers(
        out bool enabled,
        out int dumpAge,
        out int dumpCount,
        out int logAge,
        out int logCount)
    {
        enabled = DiagnosticsRetentionToggle.IsChecked == true;
        dumpAge = dumpCount = logAge = logCount = 0;
        if (!enabled)
        {
            return true;
        }

        return int.TryParse(DiagnosticsDumpAgeBox.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out dumpAge)
            && int.TryParse(DiagnosticsDumpCountBox.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out dumpCount)
            && int.TryParse(DiagnosticsLogAgeBox.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out logAge)
            && int.TryParse(DiagnosticsLogCountBox.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out logCount);
    }

    private void OnDiagnosticsRetentionToggled(object sender, RoutedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        var enabled = DiagnosticsRetentionToggle.IsChecked == true;
        SetDiagnosticsRetentionInputsEnabled(enabled);
        PushDiagnosticsDraft();
    }

    private void OnDiagnosticsNumberChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        PushDiagnosticsDraft();
    }

    /// <summary>Puts the four numbers into the draft and live-previews them.</summary>
    private void PushDiagnosticsDraft()
    {
        if (_draft is null || DiagnosticsRetentionToggle is null)
        {
            return;
        }

        if (!TryCollectDiagnosticsNumbers(out var enabled, out var dumpAge, out var dumpCount, out var logAge, out var logCount))
        {
            return;
        }

        _draft.Update(_draft.Current with
        {
            Diagnostics = new DiagnosticsSettings(
                RetentionEnabled: enabled,
                DumpMaxAgeDays: dumpAge,
                DumpMaxCount: dumpCount,
                LogMaxAgeDays: logAge,
                LogMaxCount: logCount),
        });
        UpdateStatus();
        PreviewNow();
    }

    private void OnDeleteOneDiagnosticClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string path })
        {
            return;
        }

        var diagnosticsDir = string.IsNullOrEmpty(_dataRoot) ? null : Path.Combine(_dataRoot, "diagnostics");
        var logsDir = string.IsNullOrEmpty(_dataRoot) ? null : Path.Combine(_dataRoot, "logs");
        if (diagnosticsDir is null || logsDir is null)
        {
            return;
        }

        // Task M2-4D-R2 §2 (D-1): a manual delete is an explicit user command
        // and must NOT run the retention policy — a recently written file
        // always plans empty, which made this button a silent no-op. Direct
        // delete behind the same root-containment guard instead.
        DiagnosticsDeleteResult result;
        try
        {
            result = DiagnosticsDelete.DeleteExplicit(
                path, diagnosticsDir, logsDir, p =>
                {
                    try
                    {
                        File.Delete(p);
                        return true;
                    }
                    catch (Exception)
                    {
                        return false;
                    }
                });
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            ShowDiagnosticsStatus("文件被占用或无权限，请稍后再试", error: true);
            RefreshDiagnosticsList();
            return;
        }

        if (result.Deleted)
        {
            ShowDiagnosticsStatus("已删除 1 份", error: false);
        }
        else if (result.Reason == "not-found")
        {
            ShowDiagnosticsStatus("文件不存在", error: true);
        }
        else if (result.Reason == "outside-root")
        {
            ShowDiagnosticsStatus("路径无效", error: true);
        }
        else
        {
            ShowDiagnosticsStatus("文件被占用或无权限，请稍后再试", error: true);
        }

        RefreshDiagnosticsList();
    }

    /// <summary>
    /// Shows a transient status line for a diagnostics action in the bottom
    /// bar and fades it back to the saved-state text shortly after (task
    /// M2-4D-R2 §2: single delete must never be silent).
    /// </summary>
    private void ShowDiagnosticsStatus(string message, bool error)
    {
        if (StatusText is null)
        {
            return;
        }

        StatusText.Text = message;
        StatusText.SetResourceReference(
            TextBlock.ForegroundProperty,
            error ? "CsDanger" : "CsTextSecondary");

        // Task M2-4D-R2 §2: the message must stay visible for 2 seconds before
        // fading out. A BeginInvoke at Background priority would restore within
        // milliseconds on an idle UI thread, which the live verification caught
        // (the transient text was never observable) — so an actual timer it is.
        System.Windows.Threading.DispatcherTimer? fade = null;
        fade = new System.Windows.Threading.DispatcherTimer(
            TimeSpan.FromSeconds(2),
            System.Windows.Threading.DispatcherPriority.Background,
            (_, _) =>
            {
                fade!.Stop();
                if (StatusText is not null && string.Equals(StatusText.Text, message, StringComparison.Ordinal))
                {
                    UpdateStatus();
                }
            },
            Dispatcher);
        fade.Start();
    }

    private void OnOpenDiagnosticsFolderClick(object sender, RoutedEventArgs e)
    {
        var dir = string.IsNullOrEmpty(_dataRoot) ? null : Path.Combine(_dataRoot, "diagnostics");
        if (dir is not null && !Directory.Exists(dir))
        {
            _ = Directory.CreateDirectory(dir);
        }

        OpenFolder(dir);
    }

    private void OnDeleteAllDiagnosticsClick(object sender, RoutedEventArgs e)
    {
        var diagnosticsDir = string.IsNullOrEmpty(_dataRoot) ? null : Path.Combine(_dataRoot, "diagnostics");
        var logsDir = string.IsNullOrEmpty(_dataRoot) ? null : Path.Combine(_dataRoot, "logs");
        if (diagnosticsDir is null || logsDir is null)
        {
            return;
        }

        IReadOnlyList<DiagnosticsFileInfo> items;
        try
        {
            items = DiagnosticsInventory.Scan(diagnosticsDir, logsDir);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return;
        }

        if (items.Count == 0)
        {
            return;
        }

        long total = 0;
        foreach (var item in items)
        {
            total += item.Bytes;
        }

        var size = FormatSize(total);
        var confirmed = DiagnosticsDeleteConfirmOverride is not null
            ? DiagnosticsDeleteConfirmOverride(items.Count, size)
            : ConfirmDialog.Ask(
                this,
                title: "删除诊断数据",
                message: DiagnosticsDeleteAllQuestion(items.Count, size),
                confirmText: "全部删除",
                cancelText: "取消",
                danger: true);
        if (!confirmed)
        {
            return;
        }

        // Deletion through the retention policy's Apply: root checks and
        // failure collection come for free; an empty plan (nothing old) is
        // not what delete-all wants, so pass permissive options.
        var options = new DiagnosticsRetentionOptions(
            Enabled: true,
            DumpMaxAgeDays: SettingsDefaults.MaxDiagnosticsMaxAgeDays,
            DumpMaxCount: SettingsDefaults.MaxDiagnosticsMaxCount,
            LogMaxAgeDays: SettingsDefaults.MaxDiagnosticsMaxAgeDays,
            LogMaxCount: SettingsDefaults.MaxDiagnosticsMaxCount);
        var plan = DiagnosticsRetentionPolicy.Plan(items, DateTimeOffset.UtcNow, options);
        _ = DiagnosticsRetentionPolicy.Apply(
            plan,
            diagnosticsDir,
            logsDir,
            path =>
            {
                try
                {
                    File.Delete(path);
                    return true;
                }
                catch (Exception)
                {
                    return false;
                }
            });

        RefreshDiagnosticsList();
    }

    /// <summary>One row of the diagnostics file list.</summary>
    public sealed record DiagnosticsRow(
        string FullPath,
        string FileName,
        string Size,
        string Time,
        string Kind);

    // --------------------------------------------------------------- misc

    /// <summary>One row of the animation-preset combo box.</summary>
    private sealed record MotionChoice(string Id, string Label);

    private sealed record HaloStyleChoice(string Id, string Label);

    /// <summary>One row of the sprite picker.</summary>
    private sealed record SpriteOption(
        SpriteDefinition Sprite,
        string Name,
        string TypeLabel,
        string Glyph,
        ImageSource? Thumbnail,
        bool CanDelete,
        bool RevealDelete = false)
    {
        public string Id => Sprite.Id;
    }
}

/// <summary>Win32 window-style access for task S4 (taskbar-button minimize).</summary>
internal static class NativeMethods64
{
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    internal static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    internal static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
    internal static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    internal static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);
}
