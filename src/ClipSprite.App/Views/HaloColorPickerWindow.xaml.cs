using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using ClipSprite.Core.Colors;

namespace ClipSprite.App.Views;

/// <summary>
/// Picks an arbitrary halo colour: hue ring, saturation disc, value bar and a
/// hex field that accepts exactly six hexadecimal digits.
/// </summary>
/// <remarks>
/// Dragging only updates the preview; nothing is committed until 完成. That
/// keeps a cancelled pick from changing the saved setting, and it matches the
/// settings page's "changes apply immediately" rule only at the point where the
/// user has actually decided.
/// </remarks>
public partial class HaloColorPickerWindow : Window
{
    private static readonly Regex HexPattern = new(
        "^[0-9A-Fa-f]{6}$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private double _hue;
    private double _saturation = 1;
    private double _value = 1;
    private bool _syncing;
    private bool _isPickingScreen;
    private ScreenEyedropperWindow? _activeEyedropper;

    /// <summary>Creates the picker with the current colour and recent history.</summary>
    /// <param name="currentArgb">Colour the picker starts on.</param>
    /// <param name="history">Recently used colours, newest first.</param>
    /// <param name="slotIndex">
    /// When set, the picker edits that fixed slot and says so in its header;
    /// null means a temporary pick that leaves the slots alone.
    /// </param>
    public HaloColorPickerWindow(uint currentArgb, IReadOnlyList<uint> history, int? slotIndex = null)
    {
        InitializeComponent();

        SelectedArgb = currentArgb;
        SlotIndex = slotIndex;

        if (slotIndex is { } index)
        {
            HeaderText.Text = "编辑第 " + (index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) + " 个颜色";
        }

        Wheel.ColorPicked += OnWheelColorPicked;
        Closed += (_, _) => _activeEyedropper?.Cancel();
        BuildRecent(history);
        SetColor(currentArgb);
    }

    /// <summary>The colour the user confirmed; the initial colour until then.</summary>
    public uint SelectedArgb { get; private set; }

    /// <summary>The fixed slot being edited, or null for a temporary pick.</summary>
    public int? SlotIndex { get; }

    private void BuildRecent(IReadOnlyList<uint> history)
    {
        RecentPanel.Children.Clear();

        foreach (var argb in history.Take(HaloColorHistory.DefaultCapacity))
        {
            var dot = new Ellipse
            {
                Width = 22,
                Height = 22,
                Margin = new Thickness(0, 0, 8, 0),
                Fill = new SolidColorBrush(ToColor(argb)),
                StrokeThickness = 1,
                Cursor = Cursors.Hand,
                ToolTip = HexColor.ToHex(argb),
                Tag = argb,
            };
            dot.SetResourceReference(Shape.StrokeProperty, "CsHairline");

            dot.MouseLeftButtonUp += (_, e) =>
            {
                SetColor(argb);
                e.Handled = true;
            };

            RecentPanel.Children.Add(dot);
        }

        if (RecentPanel.Children.Count == 0)
        {
            RecentPanel.Visibility = Visibility.Collapsed;
            RecentLabel.Visibility = Visibility.Collapsed;
        }
    }

    private void SetColor(uint argb)
    {
        var hsv = HsvColor.FromArgb(argb);
        _hue = hsv.H;
        _saturation = hsv.S;
        _value = hsv.V;

        Wheel.SetHsv(_hue, _saturation);
        SelectedArgb = argb;

        _syncing = true;
        try
        {
            HexBox.Text = HexColor.ToHex(argb)[1..];
            HexBox.Tag = null;
        }
        finally
        {
            _syncing = false;
        }

        ShowValidHint();
        UpdateFromHsv(argb);
    }

    private void OnWheelColorPicked(object? sender, EventArgs e)
    {
        _hue = Wheel.Hue;
        _saturation = Wheel.Saturation;
        SyncFromHsv();
    }

    private void SyncFromHsv()
    {
        var argb = HsvColor.ToArgb(_hue, _saturation, _value);
        SelectedArgb = argb;
        UpdateFromHsv(argb);

        _syncing = true;
        try
        {
            HexBox.Text = HexColor.ToHex(argb)[1..];
            HexBox.Tag = null;
        }
        finally
        {
            _syncing = false;
        }

        ShowValidHint();
    }

    private void UpdateFromHsv(uint argb)
    {
        var top = HsvColor.ToArgb(_hue, _saturation, 1);
        ValueBar.Background = new LinearGradientBrush(
            ToColor(top),
            Colors.Black,
            new Point(0, 0),
            new Point(0, 1));

        Canvas.SetTop(ValueThumb, (1 - _value) * (ValueCanvas.Height - ValueThumb.Height));
        PreviewCard.BorderBrush = new SolidColorBrush(ToColor(argb));

        RgbText.Text = "R " + ((argb >> 16) & 0xFF)
            + "   G " + ((argb >> 8) & 0xFF)
            + "   B " + (argb & 0xFF);
    }

    private void OnHexChanged(object sender, TextChangedEventArgs e)
    {
        if (_syncing)
        {
            return;
        }

        if (!TryReadHex(out var argb))
        {
            ShowInvalidHint();
            return;
        }

        var hsv = HsvColor.FromArgb(argb);
        _hue = hsv.H;
        _saturation = hsv.S;
        _value = hsv.V;

        Wheel.SetHsv(_hue, _saturation);
        SelectedArgb = argb;
        ShowValidHint();
        UpdateFromHsv(argb);
    }

    private bool TryReadHex(out uint argb)
    {
        argb = 0;
        var text = HexBox.Text.Trim();
        if (text.StartsWith('#'))
        {
            text = text[1..];
        }

        return HexPattern.IsMatch(text) && HexColor.TryParse(text, out argb);
    }

    private void ShowInvalidHint()
    {
        HexBox.Tag = "invalid";
        HexHint.Text = "请输入 6 位十六进制，例如 4FA9EB";
        HexHint.SetResourceReference(TextBlock.ForegroundProperty, "CsDanger");
        DoneButton.IsEnabled = false;
    }

    private void ShowValidHint()
    {
        HexBox.Tag = null;
        HexHint.Text = "6 位十六进制";
        HexHint.SetResourceReference(TextBlock.ForegroundProperty, "CsTextTertiary");
        DoneButton.IsEnabled = true;
    }

    private void OnValueMouseDown(object sender, MouseButtonEventArgs e)
    {
        ValueCanvas.CaptureMouse();
        PickValue(e.GetPosition(ValueCanvas).Y);
        e.Handled = true;
    }

    private void OnValueMouseMove(object sender, MouseEventArgs e)
    {
        if (ValueCanvas.IsMouseCaptured && e.LeftButton == MouseButtonState.Pressed)
        {
            PickValue(e.GetPosition(ValueCanvas).Y);
        }
    }

    private void OnValueMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (ValueCanvas.IsMouseCaptured)
        {
            ValueCanvas.ReleaseMouseCapture();
        }
    }

    private void PickValue(double y)
    {
        _value = Math.Clamp(1 - (y / ValueCanvas.Height), 0, 1);
        SyncFromHsv();
    }

    private async void OnEyedropperClick(object sender, RoutedEventArgs e)
    {
        if (_isPickingScreen)
        {
            return;
        }

        _isPickingScreen = true;
        EyedropperButton.IsEnabled = false;

        var owner = Owner;
        var prevOpacity = Opacity;
        var prevOwnerOpacity = owner?.Opacity ?? 1.0;

        try
        {
            // Never call Hide() on a modal ShowDialog() window or its owner — doing
            // so breaks WPF's modal dispatcher loop and leaves the app frozen/disabled.
            // Opacity = 0 makes layered windows completely transparent to both the
            // user and BitBlt sampling while preserving window state and message loops.
            Opacity = 0;
            IsHitTestVisible = false;
            if (owner is not null)
            {
                owner.Opacity = 0;
            }

            await System.Threading.Tasks.Task.Delay(60);

            var eyedropper = new ScreenEyedropperWindow();
            _activeEyedropper = eyedropper;
            var picked = await eyedropper.PickAsync();
            if (picked is { } argb)
            {
                SetColor(argb);
            }
        }
        finally
        {
            _activeEyedropper = null;
            if (owner is not null)
            {
                owner.Opacity = prevOwnerOpacity;
            }

            Opacity = prevOpacity;
            IsHitTestVisible = true;
            EyedropperButton.IsEnabled = true;
            _isPickingScreen = false;
            if (IsVisible)
            {
                Activate();
            }
        }
    }

    private void OnDoneClick(object sender, RoutedEventArgs e)
    {
        if (!TryReadHex(out var argb))
        {
            ShowInvalidHint();
            return;
        }

        SelectedArgb = argb;
        DialogResult = true;
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (_isPickingScreen)
            {
                _activeEyedropper?.Cancel();
                e.Handled = true;
                return;
            }

            DialogResult = false;
            e.Handled = true;
        }
    }

    private void OnHeaderDrag(object sender, MouseButtonEventArgs e)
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
            // Released before the drag started; nothing to move.
        }
    }

    private static Color ToColor(uint argb) => Color.FromArgb(
        (byte)(argb >> 24),
        (byte)(argb >> 16),
        (byte)(argb >> 8),
        (byte)argb);
}
