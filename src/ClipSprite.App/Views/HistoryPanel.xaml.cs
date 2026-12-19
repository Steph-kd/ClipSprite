using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ClipSprite.App.Feedback;
using ClipSprite.App.ViewModels;
using ClipSprite.Core.History;
using ClipSprite.Platform.Windows.Overlay;
using ClipSprite.Shell.Popup;
using ClipSprite.Shell.Settings;

namespace ClipSprite.App.Views;

/// <summary>
/// The clipboard history panel: query box, rows, empty states and the detail
/// pane, in one file shared by the popup and the settings page (task M2-4H H-8).
/// </summary>
/// <remarks>
/// <para>
/// Both hosts bind the same <see cref="HistoryPopupViewModel"/>, so a search, a
/// copy or a delete on one surface is visible on the other as soon as the view
/// model raises it - there is no second query and no second sort order to keep
/// in sync.
/// </para>
/// <para>
/// The differences between the two hosts are all in the header: the popup plugs
/// its title into <see cref="HeaderLeft"/> and its pin and close button into
/// <see cref="HeaderMiddle"/> and <see cref="HeaderEnd"/>. In the settings page
/// those slots stay empty, so there is no pin to hide and the search box takes
/// the whole row.
/// </para>
/// </remarks>
public partial class HistoryPanel : UserControl
{
    /// <summary>How long typing settles before the list re-queries (§5.13).</summary>
    public static readonly TimeSpan SearchDebounce = TimeSpan.FromMilliseconds(150);

    /// <summary>Fixed height of the detail pane in the popup.</summary>
    public const double PopupDetailHeight = HistoryPopupMetrics.DetailHeight;

    /// <summary>Hosted inside a settings page rather than the popup window.</summary>
    public static readonly DependencyProperty EmbeddedProperty = DependencyProperty.Register(
        nameof(Embedded),
        typeof(bool),
        typeof(HistoryPanel),
        new PropertyMetadata(false, OnEmbeddedChanged));

    /// <summary>Font size of the detail pane, from <c>history.detailFontSize</c>.</summary>
    public static readonly DependencyProperty DetailFontSizeProperty = DependencyProperty.Register(
        nameof(DetailFontSize),
        typeof(double),
        typeof(HistoryPanel),
        new PropertyMetadata((double)SettingsDefaults.DefaultDetailFontSize, OnDetailFontSizeChanged));

    /// <summary>Slot at the left of the search row; the popup puts its title here.</summary>
    public static readonly DependencyProperty HeaderLeftProperty = DependencyProperty.Register(
        nameof(HeaderLeft),
        typeof(object),
        typeof(HistoryPanel),
        new PropertyMetadata(null));

    /// <summary>Slot between the paused capsule and the clear button; the popup puts its pin here.</summary>
    public static readonly DependencyProperty HeaderMiddleProperty = DependencyProperty.Register(
        nameof(HeaderMiddle),
        typeof(object),
        typeof(HistoryPanel),
        new PropertyMetadata(null));

    /// <summary>Slot after the clear button; the popup puts its close button here.</summary>
    public static readonly DependencyProperty HeaderEndProperty = DependencyProperty.Register(
        nameof(HeaderEnd),
        typeof(object),
        typeof(HistoryPanel),
        new PropertyMetadata(null));

    private readonly DispatcherTimer _searchTimer;
    private HistoryPopupViewModel? _viewModel;

    /// <summary>Creates the panel.</summary>
    public HistoryPanel()
    {
        InitializeComponent();

        _searchTimer = new DispatcherTimer { Interval = SearchDebounce };
        _searchTimer.Tick += (_, _) =>
        {
            _searchTimer.Stop();
            if (_viewModel is not null)
            {
                _viewModel.SearchText = SearchBox.Text;
            }
        };

        DataContextChanged += (_, _) => Attach();
        ApplyDetailFontSize();
    }

    /// <summary>The empty space of the search row was pressed; the popup drags its window.</summary>
    public event EventHandler? DragRequested;

    /// <summary>Escape was pressed inside the panel; only the popup closes on it.</summary>
    public event EventHandler? EscapeRequested;

    /// <summary>Optional sink for diagnostics.</summary>
    public Action<string>? Log { get; set; }

    /// <summary>True when the panel fills a settings page instead of the popup.</summary>
    public bool Embedded
    {
        get => (bool)GetValue(EmbeddedProperty);
        set => SetValue(EmbeddedProperty, value);
    }

    /// <summary>Detail pane font size in device-independent pixels.</summary>
    public double DetailFontSize
    {
        get => (double)GetValue(DetailFontSizeProperty);
        set => SetValue(DetailFontSizeProperty, value);
    }

    /// <summary>Content of the left header slot.</summary>
    public object? HeaderLeft
    {
        get => GetValue(HeaderLeftProperty);
        set => SetValue(HeaderLeftProperty, value);
    }

    /// <summary>Content of the middle header slot.</summary>
    public object? HeaderMiddle
    {
        get => GetValue(HeaderMiddleProperty);
        set => SetValue(HeaderMiddleProperty, value);
    }

    /// <summary>Content of the right header slot.</summary>
    public object? HeaderEnd
    {
        get => GetValue(HeaderEndProperty);
        set => SetValue(HeaderEndProperty, value);
    }

    /// <summary>
    /// Pins the list to the popup's fixed viewport height. The settings page
    /// leaves the list on the star row so it fills whatever height the page
    /// gives the panel.
    /// </summary>
    /// <summary>
    /// H-8: the right-hand action column's live geometry — the clear button in
    /// the header and the first row's copy/delete buttons — against the panel
    /// and the window, so "is anything clipped" is a measurement rather than an
    /// opinion about a screenshot.
    /// </summary>
    internal string DescribeLayoutForDiagnostic()
    {
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        var panel = Describe(this);
        var clear = Describe(ClearButton);
        var list = Describe(ItemList);

        string rowButtons = "row=none";
        if (ItemList.Items.Count > 0
            && ItemList.ItemContainerGenerator.ContainerFromIndex(0) is System.Windows.Controls.ListBoxItem container)
        {
            var copy = FindDescendant<System.Windows.Controls.Button>(container, "复制");
            var delete = FindDescendant<System.Windows.Controls.Button>(container, "删除");
            rowButtons = (copy is null ? "copy=missing" : "copy[" + Describe(copy) + "]")
                + " " + (delete is null ? "delete=missing" : "delete[" + Describe(delete) + "]");
        }

        // What the page actually gives the panel: the panel's own width against
        // the width of the control that hosts it.
        var host = Parent as FrameworkElement;
        return "panel[" + panel + "] clear[" + clear + "] list[" + list + "] " + rowButtons
            + " hostWidth=" + ((int)Math.Round(host?.ActualWidth ?? 0)).ToString(culture)
            + " panelWidth=" + ((int)Math.Round(ActualWidth)).ToString(culture)
            + " clipToBounds=" + (this is FrameworkElement element && element.ClipToBounds);

        static string Describe(FrameworkElement element)
        {
            var origin = element.PointToScreen(new Point(0, 0));
            var c = System.Globalization.CultureInfo.InvariantCulture;
            return "x=" + ((int)Math.Round(origin.X)).ToString(c)
                + " y=" + ((int)Math.Round(origin.Y)).ToString(c)
                + " w=" + ((int)Math.Round(element.ActualWidth)).ToString(c)
                + " h=" + ((int)Math.Round(element.ActualHeight)).ToString(c);
        }
    }

    private static T? FindDescendant<T>(System.Windows.DependencyObject root, string tooltip)
        where T : FrameworkElement
    {
        var count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
        for (var index = 0; index < count; index++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, index);
            if (child is T candidate
                && candidate.ToolTip is string text
                && text.Equals(tooltip, StringComparison.Ordinal))
            {
                return candidate;
            }

            if (FindDescendant<T>(child, tooltip) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    /// <summary>
    /// H-8: the detail pane's screen rectangle, for the screenshot probe. The
    /// claim under test is where the pane sits, so the probe reads the live
    /// rectangle back instead of measuring pixels in the PNG.
    /// </summary>
    internal string DescribeDetailForDiagnostic()
    {
        var origin = DetailBorder.PointToScreen(new Point(0, 0));
        return string.Join(
            " ",
            "detailX=" + ((int)Math.Round(origin.X)).ToString(System.Globalization.CultureInfo.InvariantCulture),
            "detailY=" + ((int)Math.Round(origin.Y)).ToString(System.Globalization.CultureInfo.InvariantCulture),
            "detailWidth=" + ((int)Math.Round(DetailBorder.ActualWidth)).ToString(System.Globalization.CultureInfo.InvariantCulture),
            "detailHeight=" + ((int)Math.Round(DetailBorder.ActualHeight)).ToString(System.Globalization.CultureInfo.InvariantCulture),
            "imageVisible=" + (DetailImagePanel.Visibility == Visibility.Visible),
            "textVisible=" + (DetailTextPanel.Visibility == Visibility.Visible),
            "meta=" + (DetailImageMeta.Text ?? string.Empty));
    }

    public void SetListHeight(double height)
    {
        ListRow.Height = double.IsNaN(height) || height <= 0
            ? new GridLength(1, GridUnitType.Star)
            : new GridLength(height);
    }

    /// <summary>Puts the caret in the query box.</summary>
    public void FocusSearch()
    {
        SearchBox.Focus();
        Keyboard.Focus(SearchBox);
        UpdatePlaceholder();
    }

    /// <summary>Stops the pending re-query; called when the popup hides.</summary>
    public void CancelPendingSearch() => _searchTimer.Stop();

    /// <summary>Scrolls the given row into view.</summary>
    public void ScrollRowIntoView(int index)
    {
        if (index >= 0 && index < ItemList.Items.Count)
        {
            ItemList.ScrollIntoView(ItemList.Items[index]);
        }
    }

    /// <summary>Redraws the detail pane from the current selection.</summary>
    public void RefreshDetail() => UpdateDetail();

    /// <summary>Drops decoded preview image memory when the host window hides.</summary>
    public void ReleaseDetailImage() => DetailImage.Source = null;

    /// <summary>Updates the search placeholder; also used after a programmatic clear.</summary>
    public void UpdatePlaceholder()
    {
        if (SearchPlaceholder is not null && SearchBox is not null)
        {
            SearchPlaceholder.Visibility = string.IsNullOrEmpty(SearchBox.Text)
                ? Visibility.Visible
                : Visibility.Collapsed;
        }
    }

    private void Attach()
    {
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        }

        _viewModel = DataContext as HistoryPopupViewModel;
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        }

        UpdatePlaceholder();
        UpdateDetail();
    }

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        switch (args.PropertyName)
        {
            case nameof(HistoryPopupViewModel.SearchText):
            case nameof(HistoryPopupViewModel.Items):
                UpdatePlaceholder();
                break;

            case nameof(HistoryPopupViewModel.Detail):
                UpdateDetail();
                break;
        }
    }

    private static void OnEmbeddedChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not HistoryPanel panel)
        {
            return;
        }

        var embedded = e.NewValue is true;

        // In the embedded settings page, let the list fill the whole card and
        // show the detail card only as a floating overlay when hovering/pinning,
        // avoiding a giant idle blank box. Because an unpinned overlay has
        // IsHitTestVisible=false, it can never steal focus or trigger flicker.
        panel.SetListHeight(embedded ? double.NaN : HistoryPopupMetrics.ListViewportHeight);
        if (embedded)
        {
            Grid.SetRowSpan(panel.ListHost, 2);
            Grid.SetRow(panel.DetailBorder, 1);
            Grid.SetRowSpan(panel.DetailBorder, 2);
            Panel.SetZIndex(panel.DetailBorder, 30);
            panel.DetailBorder.Height = 148;
            panel.DetailBorder.Margin = new Thickness(10, 8, 10, 10);
            panel.DetailBorder.SetResourceReference(Border.BackgroundProperty, "CsSurface");
            panel.DetailBorder.SetResourceReference(Border.BorderBrushProperty, "CsHairline");
            panel.DetailBorder.VerticalAlignment = VerticalAlignment.Bottom;
            panel.DetailBorder.IsHitTestVisible = false;
            panel.DetailBorder.Visibility = Visibility.Collapsed;
        }
        else
        {
            Grid.SetRowSpan(panel.ListHost, 1);
            Grid.SetRow(panel.DetailBorder, 2);
            Grid.SetRowSpan(panel.DetailBorder, 1);
            Panel.SetZIndex(panel.DetailBorder, 0);
            panel.DetailBorder.Height = PopupDetailHeight;
            panel.DetailBorder.Margin = new Thickness(10, 4, 10, 10);
            panel.DetailBorder.SetResourceReference(Border.BackgroundProperty, "CsGlassCard");
            panel.DetailBorder.SetResourceReference(Border.BorderBrushProperty, "CsHairline");
            panel.DetailBorder.VerticalAlignment = VerticalAlignment.Top;
            panel.DetailBorder.IsHitTestVisible = true;
            panel.DetailBorder.Visibility = Visibility.Visible;
        }
    }

    private static void OnDetailFontSizeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => (d as HistoryPanel)?.ApplyDetailFontSize();

    private void ApplyDetailFontSize()
    {
        var size = DetailFontSize > 0 ? DetailFontSize : SettingsDefaults.DefaultDetailFontSize;

        DetailText.FontSize = size;
        DetailLinkText.FontSize = size;
        DetailUnknown.FontSize = size;
        DetailImageMeta.FontSize = size;
        DetailHiddenFiles.FontSize = Math.Max(11, size - 1);
    }

    private void OnSearchRowMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (IsInteractive(e.OriginalSource as DependencyObject))
        {
            return;
        }

        DragRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>True when the element is part of a control that owns the press.</summary>
    private static bool IsInteractive(DependencyObject? source)
    {
        for (var current = source; current is not null; current = ParentOf(current))
        {
            if (current is TextBoxBase or ButtonBase)
            {
                return true;
            }
        }

        return false;
    }

    private static DependencyObject? ParentOf(DependencyObject node)
        => node is Visual or System.Windows.Media.Media3D.Visual3D
            ? VisualTreeHelper.GetParent(node)
            : LogicalTreeHelper.GetParent(node);

    private void OnSearchTextChanged(object sender, TextChangedEventArgs e)
    {
        UpdatePlaceholder();
        if (!ReferenceEquals(sender, SearchBox))
        {
            return;
        }

        // Debounce: every keystroke used to re-query SQLite; 150 ms of quiet
        // is one query per word instead of one per character.
        _searchTimer.Stop();
        _searchTimer.Start();
    }

    private void OnPanelKeyDown(object sender, KeyEventArgs e) => HandleKey(e);

    private void HandleKey(KeyEventArgs e)
    {
        if (_viewModel is null)
        {
            return;
        }

        if (e.Key != Key.Enter || _viewModel.IsClearArmed)
        {
            // Anything typed means the user moved on from the clear button.
            _viewModel.DisarmClear();
        }

        switch (e.Key)
        {
            case Key.Escape:
                EscapeRequested?.Invoke(this, EventArgs.Empty);
                e.Handled = true;
                break;

            case Key.Enter:
                if (_viewModel.SelectedItem is { } selected)
                {
                    _ = _viewModel.CopyAsync(
                        BuildCopyRequest(selected, CopyButton: false) with
                        {
                            Source = HistoryCopySource.Keyboard,
                        });
                }

                e.Handled = true;
                break;

            case Key.Delete:
                _viewModel.DeleteSelected();
                e.Handled = true;
                break;

            case Key.Down:
                _viewModel.MoveSelection(1);
                e.Handled = true;
                break;

            case Key.Up:
                _viewModel.MoveSelection(-1);
                e.Handled = true;
                break;
        }
    }

    /// <summary>
    /// Moving the pointer onto a row moves the selection, so the detail pane is
    /// reachable with the mouse alone.
    /// </summary>
    /// <remarks>
    /// This reuses <see cref="HistoryPopupViewModel.SelectedIndex"/> - the same
    /// property the arrow keys drive - rather than introducing a second notion of
    /// "the row under the pointer". Hovering must never copy: copying stays on the
    /// click and on the copy button.
    /// </remarks>
    private long? _pinnedPreviewId;

    private void OnRowMouseEnter(object sender, MouseEventArgs e)
    {
        if (_pinnedPreviewId.HasValue)
        {
            return;
        }

        if (sender is not DependencyObject element || _viewModel is null)
        {
            return;
        }

        if (ItemsControl.ContainerFromElement(ItemList, element) is not ListBoxItem container)
        {
            return;
        }

        var index = ItemList.ItemContainerGenerator.IndexFromContainer(container);
        if (index >= 0)
        {
            _viewModel.SelectedIndex = index;
        }

        if (Embedded && !_pinnedPreviewId.HasValue)
        {
            var rowMidY = container.TranslatePoint(new Point(0, container.ActualHeight / 2.0), ListHost).Y;
            var flipToTop = ListHost.ActualHeight > 0 && rowMidY > ListHost.ActualHeight * 0.5;
            DetailBorder.VerticalAlignment = flipToTop ? VerticalAlignment.Top : VerticalAlignment.Bottom;
        }
    }

    private void OnListMouseLeave(object sender, MouseEventArgs e)
    {
        if (_pinnedPreviewId.HasValue)
        {
            return;
        }

        if (_viewModel is not null)
        {
            _viewModel.SelectedIndex = -1;
        }
    }

    private void OnPinPreviewClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is not FrameworkElement { DataContext: HistoryItemViewModel item } || _viewModel is null)
        {
            return;
        }

        if (_pinnedPreviewId == item.Id)
        {
            _pinnedPreviewId = null;
            item.IsPinnedPreview = false;
            if (Embedded)
            {
                DetailBorder.IsHitTestVisible = false;
            }
        }
        else
        {
            foreach (var existing in _viewModel.Items)
            {
                existing.IsPinnedPreview = false;
            }

            _pinnedPreviewId = item.Id;
            item.IsPinnedPreview = true;
            var index = _viewModel.Items.IndexOf(item);
            if (index >= 0)
            {
                _viewModel.SelectedIndex = index;
            }

            if (Embedded)
            {
                DetailBorder.VerticalAlignment = VerticalAlignment.Bottom;
                DetailBorder.IsHitTestVisible = true;
            }
        }

        ItemList.Items.Refresh();
    }

    private void OnRowClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: HistoryItemViewModel item } && _viewModel is not null)
        {
            _ = _viewModel.CopyAsync(BuildCopyRequest(item, CopyButton: false));
            e.Handled = true;
        }
    }

    private void OnCopyClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement { DataContext: HistoryItemViewModel item } && _viewModel is not null)
        {
            _ = _viewModel.CopyAsync(BuildCopyRequest(item, CopyButton: true, origin: sender as FrameworkElement));
        }
    }

    /// <summary>
    /// Builds the copy request with the anchor rectangle read at this instant,
    /// before the copy can close the surface the row lives on (J-3; R1 B-8
    /// adds the button itself as the first candidate). The fallback chain is:
    /// the clicked button (when the user clicked 复制), then the row
    /// container, then the panel, then the hosting window.
    /// </summary>
    internal HistoryCopyRequest BuildCopyRequest(HistoryItemViewModel item, bool CopyButton, FrameworkElement? origin = null)
    {
        var anchor = Shell.Feedback.HistoryCopyAnchor.Choose(
            origin is null ? null : TryReadRect(origin),
            TryReadRowRect(item),
            TryReadRect(this),
            System.Windows.Window.GetWindow(this) is { } owner ? TryReadRect(owner) : null);

        var source = Embedded
            ? (CopyButton ? HistoryCopySource.EmbeddedCopyButton : HistoryCopySource.EmbeddedRow)
            : (CopyButton ? HistoryCopySource.PopupCopyButton : HistoryCopySource.PopupRow);

        return new HistoryCopyRequest(item.Id, anchor, source);
    }

    /// <summary>
    /// The clicked row's rectangle in screen physical pixels. <see cref="UIElement.PointToScreen"/>
    /// already answers in device pixels; the row's own width and height are
    /// DIPs and are scaled by the window's DPI (J-3).
    /// </summary>
    private PhysicalRect? TryReadRect(FrameworkElement element)
    {
        if (element.ActualWidth <= 0 || element.ActualHeight <= 0)
        {
            return null;
        }

        try
        {
            var origin = element.PointToScreen(new Point(0, 0));
            var dpi = VisualTreeHelper.GetDpi(element);
            return new PhysicalRect(
                (int)Math.Round(origin.X),
                (int)Math.Round(origin.Y),
                (int)Math.Round(element.ActualWidth * dpi.DpiScaleX),
                (int)Math.Round(element.ActualHeight * dpi.DpiScaleY));
        }
        catch (InvalidOperationException)
        {
            // Not connected to a presentation source yet - nothing to read.
            return null;
        }
    }

    private PhysicalRect? TryReadRowRect(HistoryItemViewModel item)
    {
        if (ItemList.ItemContainerGenerator.ContainerFromItem(item) is not FrameworkElement container)
        {
            return null;
        }

        return TryReadRect(container);
    }

    private void OnDeleteClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement { DataContext: HistoryItemViewModel item } && _viewModel is not null)
        {
            _viewModel.Delete(item);
        }
    }

    private void OnClearClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        _viewModel?.RequestClear();
    }

    private void OnPausedClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        _viewModel?.RequestResume();
    }

    /// <summary>
    /// Renders the selected row in the detail pane. Image pixels are decoded
    /// with OnLoad so the blob file is not held open.
    /// </summary>
    private void UpdateDetail()
    {
        if (_viewModel is null)
        {
            return;
        }

        var detail = _viewModel.Detail;
        var kind = detail.Kind;

        if (Embedded)
        {
            if (kind == HistoryDetailKind.Empty)
            {
                DetailBorder.Visibility = Visibility.Collapsed;
                DetailBorder.IsHitTestVisible = false;
            }
            else
            {
                DetailBorder.Visibility = Visibility.Visible;
                DetailBorder.IsHitTestVisible = _pinnedPreviewId.HasValue;
            }
        }

        DetailEmpty.Visibility = kind == HistoryDetailKind.Empty ? Visibility.Visible : Visibility.Collapsed;
        DetailTextPanel.Visibility = kind == HistoryDetailKind.Text ? Visibility.Visible : Visibility.Collapsed;
        DetailTruncated.Visibility = detail.IsTruncated ? Visibility.Visible : Visibility.Collapsed;
        DetailLinkPanel.Visibility = kind == HistoryDetailKind.Link ? Visibility.Visible : Visibility.Collapsed;
        DetailImagePanel.Visibility = kind == HistoryDetailKind.Image ? Visibility.Visible : Visibility.Collapsed;
        DetailFilesPanel.Visibility = kind == HistoryDetailKind.Files ? Visibility.Visible : Visibility.Collapsed;
        DetailUnknown.Visibility = kind == HistoryDetailKind.Unknown ? Visibility.Visible : Visibility.Collapsed;

        DetailImage.Source = null;
        DetailImageFrame.Visibility = Visibility.Visible;
        DetailImageMissingText.Visibility = Visibility.Collapsed;
        if (kind == HistoryDetailKind.Image)
        {
            if (detail.IsImageMissing || string.IsNullOrWhiteSpace(detail.ImagePath))
            {
                DetailImageFrame.Visibility = Visibility.Collapsed;
                DetailImageMissingText.Visibility = Visibility.Visible;
            }
            else
            {
                try
                {
                    var image = new BitmapImage();
                    image.BeginInit();
                    image.CacheOption = BitmapCacheOption.OnLoad;
                    image.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
                    // Render slot is 256x122 DIP; 512 px stays crisp at 200% DPI
                    // while slashing 4K screenshot decode memory from ~33 MB to <1 MB.
                    image.DecodePixelWidth = 512;
                    image.UriSource = new Uri(detail.ImagePath, UriKind.Absolute);
                    image.EndInit();
                    image.Freeze();
                    DetailImage.Source = image;
                }
                catch (Exception error) when (error is IOException or NotSupportedException or UriFormatException)
                {
                    DetailImageFrame.Visibility = Visibility.Collapsed;
                    DetailImageMissingText.Visibility = Visibility.Visible;
                    Log?.Invoke("history-panel: detail image failed: " + error.GetType().Name + ": " + error.Message);
                }
            }
        }

        if (kind == HistoryDetailKind.Files && detail.HiddenFileCount > 0)
        {
            DetailHiddenFiles.Text = "还有 " + detail.HiddenFileCount + " 个文件";
            DetailHiddenFiles.Visibility = Visibility.Visible;
        }
        else
        {
            DetailHiddenFiles.Visibility = Visibility.Collapsed;
        }
    }

    private void OnOpenLinkClick(object sender, RoutedEventArgs e)
    {
        var url = _viewModel?.Detail.Url;
        if (string.IsNullOrWhiteSpace(url)
            || !Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            Log?.Invoke("history-panel: link not openable: " + url);
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
            Log?.Invoke("history-panel: opened link " + uri.AbsoluteUri);
        }
        catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            Log?.Invoke("history-panel: link open failed: " + error.GetType().Name + ": " + error.Message);
        }
    }

    private void OnFileClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: string path } || string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        try
        {
            if (File.Exists(path))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"") { UseShellExecute = true });
            }
            else if (Directory.Exists(path))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + path + "\"") { UseShellExecute = true });
            }
            else
            {
                Log?.Invoke("history-panel: file no longer exists: " + path);
            }
        }
        catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            Log?.Invoke("history-panel: reveal failed: " + error.GetType().Name + ": " + error.Message);
        }

        e.Handled = true;
    }
}