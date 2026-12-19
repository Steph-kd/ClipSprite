using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClipSprite.Core.Colors;
using SkiaSharp;

namespace ClipSprite.App.Views;

/// <summary>
/// The HSV colour wheel: a hue ring around a saturation disc.
/// </summary>
/// <remarks>
/// The bitmap is rendered once per size and cached; dragging only moves the
/// selection ring. Repainting 168×168 pixels on every mouse move would make a
/// simple drag cost tens of milliseconds per frame for no visual gain.
/// </remarks>
public sealed class ColorWheel : FrameworkElement
{
    /// <summary>Rendered at 2× so the 168 px control has clean edges.</summary>
    public const int DefaultPixelSize = 336;

    private const double InnerRatio = 62.0 / 84.0;

    private static readonly Dictionary<int, WriteableBitmap> Cache = [];

    private double _hue;
    private double _saturation = 1;

    /// <summary>Raised after the user picks a hue or saturation.</summary>
    public event EventHandler? ColorPicked;

    /// <summary>Current hue in degrees.</summary>
    public double Hue => _hue;

    /// <summary>Current saturation in [0, 1].</summary>
    public double Saturation => _saturation;

    /// <summary>Moves the selection without raising <see cref="ColorPicked"/>.</summary>
    public void SetHsv(double hue, double saturation)
    {
        _hue = NormalizeHue(hue);
        _saturation = Math.Clamp(saturation, 0, 1);
        InvalidateVisual();
    }

    /// <summary>Renders the wheel at the requested pixel size, ready for an Image.</summary>
    public static ImageSource RenderThumbnail(int pixelSize) => GetBitmap(pixelSize);

    /// <inheritdoc />
    protected override void OnRender(DrawingContext drawingContext)
    {
        var side = Math.Min(ActualWidth, ActualHeight);
        if (side <= 0)
        {
            side = 168;
        }

        drawingContext.DrawImage(GetBitmap(DefaultPixelSize), new Rect(0, 0, side, side));

        var center = side / 2;
        var radius = center * InnerRatio * _saturation;
        var angle = _hue * Math.PI / 180;
        var point = new Point(
            center + (radius * Math.Cos(angle)),
            center + (radius * Math.Sin(angle)));

        var outer = Math.Max(6, side / 21);
        drawingContext.DrawEllipse(
            null,
            new Pen(Brushes.White, 2.5),
            point,
            outer,
            outer);
        drawingContext.DrawEllipse(
            null,
            new Pen((Brush)FindResource("CsTextPrimary"), 1),
            point,
            outer + 1,
            outer + 1);
    }

    /// <inheritdoc />
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        CaptureMouse();
        Pick(e.GetPosition(this));
        e.Handled = true;
    }

    /// <inheritdoc />
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (IsMouseCaptured && e.LeftButton == MouseButtonState.Pressed)
        {
            Pick(e.GetPosition(this));
        }
    }

    /// <inheritdoc />
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (IsMouseCaptured)
        {
            ReleaseMouseCapture();
        }
    }

    private void Pick(Point point)
    {
        var side = Math.Min(ActualWidth, ActualHeight);
        if (side <= 0)
        {
            return;
        }

        var center = side / 2;
        var dx = point.X - center;
        var dy = point.Y - center;
        var distance = Math.Sqrt((dx * dx) + (dy * dy));
        var inner = center * InnerRatio;

        _saturation = Math.Clamp(distance / inner, 0, 1);

        if (distance > 0.5)
        {
            _hue = NormalizeHue(Math.Atan2(dy, dx) * 180 / Math.PI);
        }

        InvalidateVisual();
        ColorPicked?.Invoke(this, EventArgs.Empty);
    }

    private static double NormalizeHue(double hue)
    {
        hue %= 360;
        return hue < 0 ? hue + 360 : hue;
    }

    private static WriteableBitmap GetBitmap(int pixelSize)
    {
        lock (Cache)
        {
            if (Cache.TryGetValue(pixelSize, out var cached))
            {
                return cached;
            }

            var bitmap = CreateBitmap(pixelSize);
            Cache[pixelSize] = bitmap;
            return bitmap;
        }
    }

    private static WriteableBitmap CreateBitmap(int size)
    {
        using var bitmap = new SKBitmap(
            new SKImageInfo(size, size, SKColorType.Bgra8888, SKAlphaType.Premul));

        var center = size / 2f;
        var outer = center - 1;
        var inner = outer * (float)InnerRatio;

        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var dx = x + 0.5f - center;
                var dy = y + 0.5f - center;
                var distance = Math.Sqrt((dx * dx) + (dy * dy));

                if (distance > outer)
                {
                    bitmap.SetPixel(x, y, SKColors.Transparent);
                    continue;
                }

                var hue = (Math.Atan2(dy, dx) * 180 / Math.PI + 360) % 360;
                var saturation = distance <= inner ? distance / inner : 1.0;
                var argb = HsvColor.ToArgb(hue, saturation, 1);

                bitmap.SetPixel(
                    x,
                    y,
                    new SKColor(
                        (byte)(argb >> 16),
                        (byte)(argb >> 8),
                        (byte)argb,
                        (byte)(argb >> 24)));
            }
        }

        var writeable = new WriteableBitmap(size, size, 96, 96, PixelFormats.Bgra32, null);
        writeable.WritePixels(
            new Int32Rect(0, 0, size, size),
            bitmap.Bytes.ToArray(),
            bitmap.RowBytes,
            0);
        writeable.Freeze();
        return writeable;
    }
}
