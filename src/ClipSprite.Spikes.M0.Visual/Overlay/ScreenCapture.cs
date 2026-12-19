using System.Runtime.InteropServices;
using ClipSprite.Platform.Windows.Overlay;
using SkiaSharp;

namespace ClipSprite.Spikes.M0.Visual.Overlay;

/// <summary>
/// Captures the composited desktop for a rectangle, in physical pixels.
/// </summary>
/// <remarks>
/// A screen capture (rather than a dump of the offscreen surface) is the only
/// way to show what the user actually sees: DWM composites the layered window
/// over whatever is behind it, so a premultiplication mistake or a wrong alpha
/// format shows up here and not in the source bitmap.
/// </remarks>
internal static class ScreenCapture
{
    /// <summary>BitBlt's <c>CAPTUREBLT</c>: include layered windows in the capture.</summary>
    private const int CaptureBlt = 0x40000000;

    internal static SKBitmap Capture(PhysicalRect rect)
    {
        if (rect.Width <= 0 || rect.Height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(rect), rect, "Capture rectangle must have a positive extent.");
        }

        var screenDc = OverlayNativeMethods.GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero)
        {
            throw new InvalidOperationException("GetDC(NULL) returned NULL; no screen DC available.");
        }

        var memoryDc = OverlayNativeMethods.CreateCompatibleDC(screenDc);
        var dib = IntPtr.Zero;

        try
        {
            // Negative height selects a top-down DIB, matching SKBitmap's row order.
            var info = new OverlayNativeMethods.BITMAPINFO
            {
                bmiHeader = new OverlayNativeMethods.BITMAPINFOHEADER
                {
                    biSize = (uint)Marshal.SizeOf<OverlayNativeMethods.BITMAPINFOHEADER>(),
                    biWidth = rect.Width,
                    biHeight = -rect.Height,
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = OverlayNativeMethods.BI_RGB,
                },
            };

            dib = OverlayNativeMethods.CreateDIBSection(
                screenDc,
                ref info,
                OverlayNativeMethods.DIB_RGB_COLORS,
                out var bits,
                IntPtr.Zero,
                0);

            if (dib == IntPtr.Zero || bits == IntPtr.Zero)
            {
                throw new InvalidOperationException("CreateDIBSection failed for the capture surface.");
            }

            var previous = OverlayNativeMethods.SelectObject(memoryDc, dib);
            try
            {
                var ok = OverlayNativeMethods.BitBlt(
                    memoryDc,
                    0,
                    0,
                    rect.Width,
                    rect.Height,
                    screenDc,
                    rect.Left,
                    rect.Top,
                    OverlayNativeMethods.SRCCOPY | CaptureBlt);

                if (!ok)
                {
                    throw new InvalidOperationException("BitBlt of the screen region failed.");
                }

                return CopyOut(bits, rect.Width, rect.Height);
            }
            finally
            {
                OverlayNativeMethods.SelectObject(memoryDc, previous);
            }
        }
        finally
        {
            if (dib != IntPtr.Zero)
            {
                OverlayNativeMethods.DeleteObject(dib);
            }

            OverlayNativeMethods.DeleteDC(memoryDc);
            OverlayNativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    private static SKBitmap CopyOut(IntPtr bits, int width, int height)
    {
        var sourceStride = width * 4;
        var total = sourceStride * height;

        var buffer = new byte[total];
        Marshal.Copy(bits, buffer, 0, total);

        // Screen pixels are opaque, so premultiplied and straight agree.
        var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
        var destination = bitmap.GetPixels();
        var destinationStride = bitmap.RowBytes;

        for (var y = 0; y < height; y++)
        {
            Marshal.Copy(buffer, y * sourceStride, IntPtr.Add(destination, y * destinationStride), sourceStride);
        }

        return bitmap;
    }

    /// <summary>
    /// Distinct rounded luminance values along a vertical line, used to show
    /// that the halo really is several different alphas rather than one band.
    /// </summary>
    internal static IReadOnlyList<int> DistinctLumaLevels(SKBitmap bitmap, int x, int yStart, int yEnd)
    {
        ArgumentNullException.ThrowIfNull(bitmap);

        var levels = new SortedSet<int>();
        var pixels = bitmap.GetPixelSpan();

        for (var y = Math.Max(0, yStart); y < Math.Min(bitmap.Height, yEnd); y++)
        {
            var offset = (y * bitmap.RowBytes) + (x * 4);
            if (offset < 0 || offset + 2 >= pixels.Length)
            {
                continue;
            }

            var b = pixels[offset];
            var g = pixels[offset + 1];
            var r = pixels[offset + 2];

            // Integer Rec.601 luma, rounded.
            var luma = (int)Math.Round((0.114 * b) + (0.587 * g) + (0.299 * r), MidpointRounding.AwayFromZero);
            levels.Add(luma);
        }

        return [.. levels];
    }
}
