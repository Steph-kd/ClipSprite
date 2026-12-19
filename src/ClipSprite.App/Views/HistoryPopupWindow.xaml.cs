using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using ClipSprite.App.ViewModels;
using ClipSprite.Shell.Popup;

namespace ClipSprite.App.Views;

/// <summary>The history popup: a borderless window around <see cref="HistoryPanel"/>.</summary>
/// <remarks>
/// Closing is driven by <see cref="Window.Deactivated"/> rather than a global
/// mouse hook: WPF already knows when this window loses activation. The one
/// case that must not close the popup is a click on our own tray icon, which
/// deactivates the popup on its way to showing the menu - the shell notes that
/// click with <see cref="NoteTrayClick"/> so the deactivation it causes is
/// ignored.
/// </remarks>
public partial class HistoryPopupWindow : Window
{
    /// <summary>How long after a tray click a deactivation is treated as that click.</summary>
    public static readonly TimeSpan TrayClickGrace = PopupDeactivatePolicy.TrayClickGrace;

    /// <summary>How long typing settles before the list re-queries (§5.13).</summary>
    public static readonly TimeSpan SearchDebounce = HistoryPanel.SearchDebounce;

    private readonly HistoryPopupViewModel _viewModel;
    private readonly ToggleButton _pinToggle;
    private DateTime _lastTrayClickUtc = DateTime.MinValue;
    private bool _dragging;
    private bool _isPinned;

    /// <summary>Creates the window for a view model.</summary>
    public HistoryPopupWindow(HistoryPopupViewModel viewModel)
    {
        InitializeComponent();

        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        DataContext = viewModel;

        // The height is set here rather than bound in XAML: a binding on
        // Window.Height does not resolve before the window is shown, and a NaN
        // height with SizeToContent=Manual lets the content decide the size -
        // which made one preview line 753 px tall instead of 632.
        Height = _viewModel.PopupHeight;

        // Task M2-4J F-1: a pinned popup survives a copy, because the user
        // pinned it to keep copying. It never survives a user close.
        _viewModel.CloseRequested += (_, reason) => ApplyCloseRequest(reason);
        _viewModel.ScrollToRequested += PanelControl.ScrollRowIntoView;
        _viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(HistoryPopupViewModel.PopupHeight))
            {
                Height = _viewModel.PopupHeight;
            }
            else if (args.PropertyName == nameof(HistoryPopupViewModel.ListHeight))
            {
                PanelControl.SetListHeight(_viewModel.ListHeight);
            }
        };

        // The pin lives in the panel's middle header slot. It is built here
        // rather than named in XAML because a name inside a UserControl's
        // property element would register in the panel's namescope.
        _pinToggle = new ToggleButton
        {
            Margin = new Thickness(0, 0, 4, 0),
            ToolTip = "钉住，点击别处不关闭",
            Style = (Style)FindResource("PinToggleStyle"),
        };
        _pinToggle.Click += OnPinChanged;
        PanelControl.HeaderMiddle = _pinToggle;

        PanelControl.SetListHeight(_viewModel.ListHeight);
        PanelControl.Embedded = false;
        PanelControl.DragRequested += (_, _) => DragPopup();
        PanelControl.EscapeRequested += (_, _) => CloseFromUser();

        Deactivated += OnDeactivated;
        IsVisibleChanged += OnVisibleChanged;
        PreviewMouseDown += (_, _) => _viewModel.DisarmClear();
        SizeChanged += (_, e) =>
        {
            if (e.HeightChanged && IsLoaded)
            {
                PanelControl.SetListHeight(double.NaN);
            }
        };
        WindowResizeGrips.Install(this, WindowRoot, new Thickness(0));
    }

    /// <summary>The shared history panel, so callers and tests can reach its widgets.</summary>
    public HistoryPanel Panel => PanelControl;


    /// <summary>Optional sink for show/hide diagnostics.</summary>
    public Action<string>? Log
    {
        get => PanelControl.Log;
        set => PanelControl.Log = value;
    }

    /// <summary>Font size of the detail pane, from <c>history.detailFontSize</c>.</summary>
    public double DetailFontSize
    {
        get => PanelControl.DetailFontSize;
        set => PanelControl.DetailFontSize = value;
    }

    /// <summary>
    /// Reads the position the user last dragged the popup to, if any (§2.6 R6).
    /// Null means nothing has been saved and the popup follows the cursor.
    /// </summary>
    public Func<PopupSavedPosition>? SavedPosition { get; set; }

    /// <summary>Called with the new left/top after a drag, so the shell can persist it.</summary>
    public Action<int, int>? PositionChanged { get; set; }

    /// <summary>Records that the tray icon was clicked, so the coming deactivation is ignored.</summary>
    public void NoteTrayClick() => _lastTrayClickUtc = DateTime.UtcNow;

    /// <summary>
    /// Creates the underlying window handle during start-up instead of on the
    /// first <see cref="Show"/>.
    /// </summary>
    /// <remarks>
    /// The first Show() of a layered (AllowsTransparency) window is much more
    /// expensive than every later one: on this machine an empty one costs
    /// 182-477 ms, against 25-84 ms once the handle already exists. The S15
    /// budget is 300 ms for the first frame, and with 100 rows the popup
    /// measured 364-376 ms cold against 15-36 ms warm - the whole overrun was
    /// handle creation, not the rows (an empty history cost the same 315-358 ms).
    /// Paying it once at start-up, where nothing is waiting on a keystroke,
    /// brings a first-ever open inside the budget.
    /// </remarks>
    public void WarmUp()
    {
        var helper = new System.Windows.Interop.WindowInteropHelper(this);
        _ = helper.EnsureHandle();
    }

    /// <summary>Shows the popup near the mouse, refreshing the list first.</summary>
    public void ShowForTray()
    {
        _viewModel.Refresh();
        _viewModel.RefreshPaused();
        _viewModel.IsOpen = true;

        // Pinning is per-open, never persisted: the next open starts unpinned.
        _isPinned = false;
        _pinToggle.IsChecked = false;

        PositionForOpen();
        Show();
        Activate();

        PanelControl.FocusSearch();
        Log?.Invoke("popup: show-for-tray visible=" + IsVisible + " at " + Left + "," + Top);
    }

    /// <summary>Hides the popup and clears the open flag.</summary>
    public new void Hide()
    {
        PanelControl.CancelPendingSearch();
        _viewModel.DisarmClear();
        _viewModel.IsOpen = false;
        base.Hide();
        Log?.Invoke("popup: hidden");
    }

    /// <summary>Whether the popup is currently on screen.</summary>
    public bool IsPopupOpen => IsVisible;

    private void OnVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is false)
        {
            _viewModel.IsOpen = false;
            PanelControl.ReleaseDetailImage();
            GC.Collect(2, GCCollectionMode.Optimized, blocking: false, compacting: true);
        }
    }

    private void OnDeactivated(object? sender, EventArgs e)
    {
        // The rule itself lives in PopupDeactivatePolicy so it can be asserted
        // without a desktop.
        var action = PopupDeactivatePolicy.Decide(
            DateTime.UtcNow - _lastTrayClickUtc,
            _isPinned);

        switch (action)
        {
            case PopupDeactivateAction.Ignore:
                // A click on our tray icon deactivates the popup a moment before
                // the tray menu opens; closing here would make the icon feel broken.
                Log?.Invoke("popup: deactivated inside tray-click grace, staying open");
                break;

            case PopupDeactivateAction.StayOpen:
                // Pinned: losing activation must not close the popup, and this
                // handler must not re-activate it either - the keystrokes that
                // follow belong to the application the user just clicked.
                Log?.Invoke("popup: deactivated while pinned, staying open");
                break;

            default:
                Log?.Invoke("popup: deactivated, hiding");
                CloseFromUser();
                break;
        }
    }

    /// <summary>
    /// Places the popup: at the position the user dragged it to when there is
    /// one, otherwise near the cursor. The rule itself lives in
    /// <see cref="PopupPlacementSolver"/> so it can be tested without a window.
    /// </summary>
    private void PositionForOpen()
    {
        var cursor = GetCursorPos(out var point)
            ? new PopupPoint(point.X, point.Y)
            : new PopupPoint(
                (int)Math.Round(SystemParameters.WorkArea.Right),
                (int)Math.Round(SystemParameters.WorkArea.Bottom));

        // Use the actual monitor under the cursor (in physical pixels), NOT
        // SystemParameters.WorkArea (primary monitor DIPs only), so dual-monitor
        // and 125%/150% DPI setups never strand the popup across the bezel.
        var workPx = GetMonitorWorkAreaPx(cursor.X, cursor.Y);
        var scaleX = 1.0;
        var scaleY = 1.0;
        if (PresentationSource.FromVisual(this)?.CompositionTarget is { } target)
        {
            scaleX = target.TransformToDevice.M11 > 0 ? target.TransformToDevice.M11 : 1.0;
            scaleY = target.TransformToDevice.M22 > 0 ? target.TransformToDevice.M22 : 1.0;
        }

        var heightDip = Math.Max(MinHeight, _viewModel.PopupHeight + 16);
        var widthDip = Math.Max(MinWidth, Width + 20);
        var heightPx = (int)Math.Round(heightDip * scaleY);
        var widthPx = (int)Math.Round(widthDip * scaleX);

        var saved = SavedPosition?.Invoke() ?? PopupSavedPosition.None;
        // If a saved position falls outside the active monitor's work area
        // (e.g. from an earlier monitor/DPI layout), discard it and open near
        // the cursor inside the current monitor instead of clamping to a seam.
        var savedArea = saved.HasValue && !IsInsideMonitor(saved.Left, saved.Top, widthPx, heightPx, workPx)
            ? PopupSavedPosition.None
            : saved;

        var placement = PopupPlacementSolver.Solve(
            savedArea,
            workPx,
            widthPx,
            heightPx,
            cursor);

        Left = placement.Left / scaleX;
        Top = placement.Top / scaleY;

        if (placement.Clamped)
        {
            Log?.Invoke($"popup: clamped to active monitor workArea=({workPx.Left},{workPx.Top},{workPx.Width}x{workPx.Height}) at {Left:F0},{Top:F0}");
        }
    }

    private static bool IsInsideMonitor(int left, int top, int width, int height, PopupArea work)
    {
        var right = left + Math.Max(1, width);
        var bottom = top + Math.Max(1, height);
        return left >= work.Left - 8
            && top >= work.Top - 8
            && right <= work.Left + work.Width + 8
            && bottom <= work.Top + work.Height + 8;
    }

    private static PopupArea GetMonitorWorkAreaPx(int x, int y)
    {
        const uint monitorDefaultToNearest = 2;
        var pt = new POINT { X = x, Y = y };
        var monitor = MonitorFromPoint(pt, monitorDefaultToNearest);
        if (monitor != IntPtr.Zero)
        {
            var info = new MonitorInfo { Size = System.Runtime.InteropServices.Marshal.SizeOf<MonitorInfo>() };
            if (GetMonitorInfoW(monitor, ref info))
            {
                return new PopupArea(
                    info.Work.Left,
                    info.Work.Top,
                    Math.Max(1, info.Work.Right - info.Work.Left),
                    Math.Max(1, info.Work.Bottom - info.Work.Top));
            }
        }

        var work = SystemParameters.WorkArea;
        return new PopupArea(
            (int)Math.Round(work.Left),
            (int)Math.Round(work.Top),
            (int)Math.Round(work.Width),
            (int)Math.Round(work.Height));
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct RectStruct
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public RectStruct Monitor;
        public RectStruct Work;
        public uint Flags;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MonitorInfo lpmi);

    /// <summary>
    /// Drags the popup and remembers where it was dropped. The panel raises
    /// <see cref="HistoryPanel.DragRequested"/> only when the press landed on
    /// the empty part of its search row, so the query box and the buttons keep
    /// their normal meaning.
    /// </summary>
    private void DragPopup()
    {
        if (_dragging)
        {
            return;
        }

        _dragging = true;
        try
        {
            DragMove();
        }
        catch (InvalidOperationException)
        {
            // DragMove throws when the button was already released (a fast
            // click); there is nothing to drag in that case.
            return;
        }
        finally
        {
            _dragging = false;
        }

        var scaleX = 1.0;
        var scaleY = 1.0;
        if (PresentationSource.FromVisual(this)?.CompositionTarget is { } target)
        {
            scaleX = target.TransformToDevice.M11 > 0 ? target.TransformToDevice.M11 : 1.0;
            scaleY = target.TransformToDevice.M22 > 0 ? target.TransformToDevice.M22 : 1.0;
        }

        var left = (int)Math.Round(Left * scaleX);
        var top = (int)Math.Round(Top * scaleY);
        Log?.Invoke(FormattableString.Invariant($"popup: dragged to {left},{top}"));
        PositionChanged?.Invoke(left, top);
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => CloseFromUser();

    /// <summary>Closes the popup because the user asked - pinned or not.</summary>
    private void CloseFromUser() => ApplyCloseRequest(PopupCloseReason.UserClosed);

    /// <summary>
    /// The one place the close reason is honoured (task M2-4J F-1): a copy only
    /// closes an unpinned popup, and every other reason always closes.
    /// </summary>
    private void ApplyCloseRequest(PopupCloseReason reason)
    {
        if (reason == PopupCloseReason.CopyCompleted && _isPinned)
        {
            Log?.Invoke("popup: copy kept open (pinned)");
            return;
        }

        Hide();
    }

    private void OnPinChanged(object sender, RoutedEventArgs e)
    {
        _isPinned = _pinToggle.IsChecked == true;
        Log?.Invoke("popup: pin=" + _isPinned);
    }

    /// <summary>
    /// Sets the pinned state without a click, for the <c>popup-window</c>
    /// diagnostic: a screenshot probe cannot synthesise a click on a locked
    /// desktop, so it writes the state into the run instead.
    /// </summary>
    internal void ApplyPinForDiagnostic(bool pinned)
    {
        _isPinned = pinned;
        _pinToggle.IsChecked = pinned;
        Log?.Invoke("popup: pin=" + _isPinned + " (diagnostic)");
    }

    /// <summary>
    /// Task M2-4J F-1/F-2: clicks the header's copy-affecting controls through
    /// the same handlers the user's mouse reaches, so the pin-then-copy and the
    /// close-button-hover evidence come from real product code.
    /// </summary>
    /// <param name="action">
    /// <c>copy</c>, <c>close</c>, or <c>report</c>.
    /// </param>
    internal string ActForDiagnostic(string action) => action.ToLowerInvariant() switch
    {
        "copy" => CopyForDiagnostic(),
        "close" => CloseForDiagnostic(),
        "report" => ReportForDiagnostic(),
        _ => "action=unknown:" + action,
    };

    /// <summary>
    /// Where the header's pin and close controls sit on screen, plus the state
    /// the capture script needs to assert after a copy. Screen coordinates are
    /// what a probe parks the cursor on to produce a real hover.
    /// </summary>
    internal string ReportForDiagnostic()
    {
        var close = PanelControl.HeaderEnd as FrameworkElement;
        var closeRect = close is null ? default : ToScreen(close);
        var pinRect = ToScreen(_pinToggle);
        return string.Join(
            " ",
            "pinned=" + _isPinned,
            "visible=" + IsVisible,
            "closeButton=" + Describe(closeRect),
            "pinButton=" + Describe(pinRect),
            "copies=" + _diagnosticCopies);

        static string Describe(Rect rect) => rect.IsEmpty
            ? "none"
            : ((int)rect.Left) + "," + ((int)rect.Top) + "," + ((int)rect.Width) + "," + ((int)rect.Height);
    }

    private int _diagnosticCopies;

    private string CopyForDiagnostic()
    {
        if (_viewModel.SelectedItem is null)
        {
            return "copy=no-selection";
        }

        // The same request the list's own copy button builds, so F-1 is judged
        // on the path the user takes - the pin decision belongs to the view
        // model's close request, not to whoever asked for the copy.
        var request = PanelControl.BuildCopyRequest(_viewModel.SelectedItem, CopyButton: true);
        var copy = _viewModel.CopyAsync(request);
        if (!copy.IsCompleted)
        {
            // Pump the dispatcher instead of blocking the UI thread: the C3 gate
            // forbids sync-over-async here, and a diagnostic that froze the
            // window it is photographing would change what it measures.
            var frame = new DispatcherFrame();
            copy.ContinueWith(
                _ => frame.Continue = false,
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
            Dispatcher.PushFrame(frame);
        }

        _diagnosticCopies++;
        Log?.Invoke("popup: copy " + _diagnosticCopies + " visible=" + IsVisible);
        return "copy=" + _diagnosticCopies + " visible=" + IsVisible + " pinned=" + _isPinned;
    }

    private string CloseForDiagnostic()
    {
        if (PanelControl.HeaderEnd is Button close)
        {
            close.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        }

        return "close visible=" + IsVisible;
    }

    private static Rect ToScreen(FrameworkElement element)
    {
        if (element is null || !element.IsVisible)
        {
            return Rect.Empty;
        }

        try
        {
            var origin = element.PointToScreen(new Point(0, 0));
            return new Rect(origin.X, origin.Y, element.ActualWidth, element.ActualHeight);
        }
        catch (InvalidOperationException)
        {
            return Rect.Empty;
        }
    }

    private static bool GetCursorPos(out POINT point) => NativeCursor.GetCursorPos(out point);

    /// <summary>Position structure for the cursor query.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct POINT
    {
        /// <summary>Screen x.</summary>
        public int X;

        /// <summary>Screen y.</summary>
        public int Y;
    }

    private static class NativeCursor
    {
        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetCursorPos(out POINT point);
    }
}