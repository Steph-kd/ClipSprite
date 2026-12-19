using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using ClipSprite.Core.Colors;

namespace ClipSprite.App.Views;

/// <summary>
/// Non-modal full-virtual-screen eyedropper overlay that samples the live
/// screen pixel under the cursor without nesting a second modal ShowDialog()
/// loop or hiding modal owner windows.
/// </summary>
internal sealed class ScreenEyedropperWindow : Window
{
    private readonly Canvas _canvas;
    private readonly Border _loupe;
    private readonly Ellipse _swatch;
    private readonly TextBlock _hexLabel;
    private readonly TaskCompletionSource<uint?> _tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private IntPtr _screenDc;
    private IntPtr _memDc;
    private IntPtr _pixelBitmap;
    private IntPtr _oldBitmap;
    private bool _finished;
    private int _lastX = int.MinValue;
    private int _lastY = int.MinValue;
    private uint _lastArgb = 0xFF4FA9EBu;

    public ScreenEyedropperWindow()
    {
        Title = "屏幕取色";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));
        Topmost = true;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        Cursor = Cursors.Cross;

        Left = SystemParameters.VirtualScreenLeft;
        Top = SystemParameters.VirtualScreenTop;
        Width = SystemParameters.VirtualScreenWidth;
        Height = SystemParameters.VirtualScreenHeight;

        _swatch = new Ellipse
        {
            Width = 16,
            Height = 16,
            Stroke = new SolidColorBrush(Color.FromArgb(0x28, 0x00, 0x00, 0x00)),
            StrokeThickness = 1,
            VerticalAlignment = VerticalAlignment.Center,
        };

        _hexLabel = new TextBlock
        {
            Margin = new Thickness(7, 0, 0, 0),
            FontFamily = new FontFamily("Consolas, Segoe UI"),
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(0x1A, 0x22, 0x30)),
            VerticalAlignment = VerticalAlignment.Center,
            Text = "#4FA9EB",
        };

        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
        };
        row.Children.Add(_swatch);
        row.Children.Add(_hexLabel);

        _loupe = new Border
        {
            Padding = new Thickness(8, 5, 10, 5),
            CornerRadius = new CornerRadius(12),
            Background = new SolidColorBrush(Color.FromArgb(0xF5, 0xFF, 0xFF, 0xFF)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0xD6, 0xE4, 0xF4)),
            BorderThickness = new Thickness(1),
            IsHitTestVisible = false,
            Child = row,
        };

        _canvas = new Canvas { IsHitTestVisible = false };
        _canvas.Children.Add(_loupe);
        Content = _canvas;

        InitSamplingResources();

        Loaded += (_, _) =>
        {
            Activate();
            Focus();
            UpdateSample(force: true);
        };

        MouseMove += (_, _) => UpdateSample(force: false);
        MouseLeftButtonDown += (_, e) =>
        {
            UpdateSample(force: true);
            Complete(_lastArgb);
            e.Handled = true;
        };
        MouseRightButtonDown += (_, e) =>
        {
            Complete(null);
            e.Handled = true;
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                Complete(null);
                e.Handled = true;
            }
        };
        Closed += (_, _) =>
        {
            ReleaseSamplingResources();
            if (!_finished)
            {
                _finished = true;
                _tcs.TrySetResult(null);
            }
        };
    }

    public Task<uint?> PickAsync()
    {
        Show();
        return _tcs.Task;
    }

    public void Cancel() => Complete(null);

    private void Complete(uint? argb)
    {
        if (_finished)
        {
            return;
        }

        _finished = true;
        _tcs.TrySetResult(argb);
        try
        {
            Close();
        }
        catch (InvalidOperationException)
        {
            // Already closing.
        }
    }

    private void UpdateSample(bool force)
    {
        if (_finished)
        {
            return;
        }

        if (GetCursorPos(out var pt))
        {
            if (force || pt.X != _lastX || pt.Y != _lastY)
            {
                _lastX = pt.X;
                _lastY = pt.Y;
                _lastArgb = SampleScreenPixel(pt.X, pt.Y);
                _swatch.Fill = new SolidColorBrush(Color.FromArgb(
                    0xFF,
                    (byte)(_lastArgb >> 16),
                    (byte)(_lastArgb >> 8),
                    (byte)_lastArgb));
                _hexLabel.Text = HexColor.ToHex(_lastArgb);
            }
        }

        var pos = Mouse.GetPosition(this);
        var x = pos.X + 18;
        var y = pos.Y + 18;
        if (ActualWidth > 0 && x + 112 > ActualWidth)
        {
            x = pos.X - 116;
        }
        if (ActualHeight > 0 && y + 34 > ActualHeight)
        {
            y = pos.Y - 38;
        }

        Canvas.SetLeft(_loupe, x);
        Canvas.SetTop(_loupe, y);
    }

    private void InitSamplingResources()
    {
        _screenDc = GetDC(IntPtr.Zero);
        if (_screenDc == IntPtr.Zero)
        {
            return;
        }

        _memDc = CreateCompatibleDC(_screenDc);
        if (_memDc == IntPtr.Zero)
        {
            return;
        }

        _pixelBitmap = CreateCompatibleBitmap(_screenDc, 1, 1);
        if (_pixelBitmap != IntPtr.Zero)
        {
            _oldBitmap = SelectObject(_memDc, _pixelBitmap);
        }
    }

    private void ReleaseSamplingResources()
    {
        if (_memDc != IntPtr.Zero)
        {
            if (_oldBitmap != IntPtr.Zero)
            {
                _ = SelectObject(_memDc, _oldBitmap);
                _oldBitmap = IntPtr.Zero;
            }

            _ = DeleteDC(_memDc);
            _memDc = IntPtr.Zero;
        }

        if (_pixelBitmap != IntPtr.Zero)
        {
            _ = DeleteObject(_pixelBitmap);
            _pixelBitmap = IntPtr.Zero;
        }

        if (_screenDc != IntPtr.Zero)
        {
            _ = ReleaseDC(IntPtr.Zero, _screenDc);
            _screenDc = IntPtr.Zero;
        }
    }

    private uint SampleScreenPixel(int x, int y)
    {
        if (_screenDc == IntPtr.Zero || _memDc == IntPtr.Zero || _pixelBitmap == IntPtr.Zero)
        {
            return _lastArgb;
        }

        // 1x1 BitBlt into a memory DC avoids the severe per-move DWM stalls seen
        // with direct GetPixel(screenDc, x, y) on some GPU drivers.
        if (!BitBlt(_memDc, 0, 0, 1, 1, _screenDc, x, y, SRCCOPY))
        {
            return _lastArgb;
        }

        var colorRef = GetPixel(_memDc, 0, 0);
        if (colorRef == 0xFFFFFFFFu)
        {
            return _lastArgb;
        }

        var r = (byte)(colorRef & 0xFF);
        var g = (byte)((colorRef >> 8) & 0xFF);
        var b = (byte)((colorRef >> 16) & 0xFF);
        return 0xFF000000u | ((uint)r << 16) | ((uint)g << 8) | b;
    }

    private const uint SRCCOPY = 0x00CC0020;

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleBitmap(IntPtr hdc, int nWidth, int nHeight);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr hObject);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr hdc, IntPtr h);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BitBlt(
        IntPtr hdcDest,
        int nXDest,
        int nYDest,
        int nWidth,
        int nHeight,
        IntPtr hdcSrc,
        int nXSrc,
        int nYSrc,
        uint dwRop);

    [DllImport("gdi32.dll")]
    private static extern uint GetPixel(IntPtr hdc, int x, int y);
}
