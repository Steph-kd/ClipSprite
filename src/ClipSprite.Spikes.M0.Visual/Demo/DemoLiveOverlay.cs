using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using ClipSprite.Core.Sprites;
using ClipSprite.Platform.Windows.Overlay;
using ClipSprite.Spikes.M0.Visual.Overlay;
using SkiaSharp;

namespace ClipSprite.Spikes.M0.Visual.Demo;

/// <summary>
/// The visible route B demo: a halo around a real selection, plus the sprite,
/// composited by <c>UpdateLayeredWindow</c> with no WPF involved.
/// </summary>
/// <remarks>
/// <para>
/// This is deliberately a separate window class from
/// <see cref="Overlay.RouteBOverlayWindow"/>. That class produced the 0.2B-1
/// latency and memory numbers, and the demo must not perturb the code path
/// those measurements came from. The presentation mechanics here are the same
/// (layered popup, 32bpp premultiplied DIB, per-pixel alpha, HTTRANSPARENT),
/// because the point is to show the chosen route doing the real job.
/// </para>
/// <para>
/// Unlike the spike, the halo and sprite are not centred on a synthetic
/// rectangle: they are placed at absolute screen coordinates derived from the
/// selection union, through <see cref="SpriteSizing"/>, <see cref="SpriteFit"/>
/// and <see cref="SpritePlacement"/>.
/// </para>
/// </remarks>
internal static class DemoLiveOverlay
{
    private const string ClassName = "ClipSpriteDemoLiveOverlay";

    /// <summary>Halo thickness around the selection, in physical pixels.</summary>
    private const int HaloInflatePx = 24;

    private static bool _classRegistered;

    private static int _hitTestCount;

    internal static Dictionary<string, object?> Run(
        PhysicalRect selection,
        int rectangleCount,
        int targetHwnd,
        uint dpi,
        DemoGeometryPlan plan,
        string outDir,
        string? spritePath,
        string spriteSource,
        double seconds)
    {
        // Read before any window exists: a locked workstation still lets every
        // call below succeed, and only this check makes that visible rather
        // than leaving a black screenshot to be explained later.
        var lockState = OverlayProbe.DetectLockState();

        using var sprite = LoadSprite(spritePath);
        var fit = plan.Fit;
        var placement = plan.Placement.Rect;

        // The geometry itself is not decided here. DemoGeometryPlan computed it
        // once, before selection.json was written, and this method only consumes
        // it - so the drawn frame and the delivered JSON cannot disagree.

        // The window has to hold both the halo and the sprite, plus their soft
        // edges, so it is the bounding box of the two.
        var halo = new PhysicalRect(
            selection.Left - HaloInflatePx,
            selection.Top - HaloInflatePx,
            selection.Width + (2 * HaloInflatePx),
            selection.Height + (2 * HaloInflatePx));
        var window = Inflate(
            Union(halo, new PhysicalRect(placement.Left, placement.Top, placement.Width, placement.Height)),
            // The glow reaches about 20 px past the halo; without this margin
            // the window edge clips it and the halo looks cut off.
            24);

        EnsureClass();

        var foregroundAtStart = OverlayProbe.ReadForeground("at-start");
        var frames = 0;
        var firstFrame = new List<double>(1);
        var frameTimes = new List<double>(64);

        var hwnd = OverlayNativeMethods.CreateWindowEx(
            OverlayNativeMethods.WS_EX_LAYERED
                | OverlayNativeMethods.WS_EX_TRANSPARENT
                | OverlayNativeMethods.WS_EX_TOOLWINDOW
                | OverlayNativeMethods.WS_EX_TOPMOST
                | OverlayNativeMethods.WS_EX_NOACTIVATE,
            ClassName,
            "ClipSprite demo overlay (route B)",
            OverlayNativeMethods.WS_POPUP,
            window.Left,
            window.Top,
            window.Width,
            window.Height,
            IntPtr.Zero,
            IntPtr.Zero,
            OverlayNativeMethods.GetModuleHandle(IntPtr.Zero),
            IntPtr.Zero);

        if (hwnd == IntPtr.Zero)
        {
            throw new InvalidOperationException(
                $"CreateWindowEx failed for the demo overlay (Win32 error {Marshal.GetLastWin32Error()}).");
        }

        var surface = OverlayPainter.CreateSurface(window.Width, window.Height);
        var screenDc = OverlayNativeMethods.GetDC(IntPtr.Zero);
        var memoryDc = OverlayNativeMethods.CreateCompatibleDC(screenDc);
        var info = new OverlayNativeMethods.BITMAPINFO
        {
            bmiHeader = new OverlayNativeMethods.BITMAPINFOHEADER
            {
                biSize = (uint)Marshal.SizeOf<OverlayNativeMethods.BITMAPINFOHEADER>(),
                biWidth = window.Width,
                biHeight = -window.Height,
                biPlanes = 1,
                biBitCount = 32,
                biCompression = OverlayNativeMethods.BI_RGB,
            },
        };

        var dib = OverlayNativeMethods.CreateDIBSection(
            screenDc,
            ref info,
            OverlayNativeMethods.DIB_RGB_COLORS,
            out var dibBits,
            IntPtr.Zero,
            0);

        if (dib == IntPtr.Zero || dibBits == IntPtr.Zero)
        {
            throw new InvalidOperationException("CreateDIBSection failed for the demo overlay surface.");
        }

        var previousObject = OverlayNativeMethods.SelectObject(memoryDc, dib);

        // Selection and sprite in window-local coordinates.
        var haloLocal = ToLocal(halo, window);
        var spriteBoxLocal = ToLocal(
            new PhysicalRect(placement.Left, placement.Top, placement.Width, placement.Height),
            window);
        var spriteInkLocal = new SKRect(
            spriteBoxLocal.Left + fit.X,
            spriteBoxLocal.Top + fit.Y,
            spriteBoxLocal.Left + fit.X + fit.Width,
            spriteBoxLocal.Top + fit.Y + fit.Height);

        try
        {
            void Present(double phase)
            {
                Paint(surface, haloLocal, spriteInkLocal, sprite, phase);
                CopyToDib(surface, dibBits);

                var destination = new OverlayNativeMethods.POINT(window.Left, window.Top);
                var sizeOfWindow = new OverlayNativeMethods.SIZE(window.Width, window.Height);
                var source = new OverlayNativeMethods.POINT(0, 0);
                var blend = new OverlayNativeMethods.BLENDFUNCTION
                {
                    BlendOp = OverlayNativeMethods.AC_SRC_OVER,
                    BlendFlags = 0,
                    SourceConstantAlpha = 255,
                    AlphaFormat = OverlayNativeMethods.AC_SRC_ALPHA,
                };

                if (!OverlayNativeMethods.UpdateLayeredWindow(
                        hwnd,
                        screenDc,
                        ref destination,
                        ref sizeOfWindow,
                        memoryDc,
                        ref source,
                        0,
                        ref blend,
                        OverlayNativeMethods.ULW_ALPHA))
                {
                    throw new InvalidOperationException(
                        $"UpdateLayeredWindow failed (Win32 error {Marshal.GetLastWin32Error()}).");
                }
            }

            var warmup = Stopwatch.StartNew();
            Present(0);
            OverlayNativeMethods.ShowWindow(hwnd, OverlayNativeMethods.SW_SHOWNOACTIVATE);
            OverlayNativeMethods.SetWindowPos(
                hwnd,
                OverlayNativeMethods.HWND_TOPMOST,
                0,
                0,
                0,
                0,
                OverlayNativeMethods.SWP_NOMOVE | OverlayNativeMethods.SWP_NOSIZE | OverlayNativeMethods.SWP_NOACTIVATE);
            _ = OverlayNativeMethods.DwmFlush();
            warmup.Stop();
            firstFrame.Add(warmup.Elapsed.TotalMilliseconds);

            var foregroundWatch = new OverlayProbe.ForegroundWatch(hwnd);
            foregroundWatch.Start();

            // Animate for the requested duration so a person watching the
            // screen sees the halo breathe rather than a frozen image.
            var clock = Stopwatch.StartNew();
            while (clock.Elapsed.TotalSeconds < seconds)
            {
                var frame = Stopwatch.StartNew();
                Present(clock.Elapsed.TotalSeconds);
                _ = OverlayNativeMethods.DwmFlush();
                frame.Stop();
                frameTimes.Add(frame.Elapsed.TotalMilliseconds);
                frames++;
            }

            clock.Stop();
            OverlayNativeMethods.PumpMessages(150);

            // Evidence while the window is still on screen.
            var screenshotPath = Path.Combine(outDir, "screenshot.png");
            using (var capture = ScreenCapture.Capture(window))
            {
                OverlayPainter.SavePng(capture, screenshotPath);
            }

            var overlayPath = Path.Combine(outDir, "overlay.png");
            OverlayPainter.SavePng(surface, overlayPath);

            var clickThrough = ProbeClickThrough(hwnd, window, selection, placement, targetHwnd);
            var flags = OverlayProbe.ReadWindowFlags(hwnd);

            var foregroundAfter = OverlayProbe.ReadForeground("after-run");
            var foregroundSamples = foregroundWatch.Result();
            foregroundWatch.Dispose();

            OverlayNativeMethods.ShowWindow(hwnd, OverlayNativeMethods.SW_HIDE);
            OverlayNativeMethods.PumpMessages(80);

            var beforePid = (uint)foregroundAtStart["pid"]!;
            var afterPid = (uint)foregroundAfter["pid"]!;

            return new Dictionary<string, object?>
            {
                ["scenario"] = "demo-live",
                ["route"] = "b",
                ["routeDescription"] = "Win32 layered popup + UpdateLayeredWindow + SkiaSharp premultiplied BGRA; no WPF media system",
                ["overlayHwnd"] = hwnd.ToInt64(),
                ["overlayWindowRect"] = window.ToString(),
                ["targetHwnd"] = targetHwnd,
                ["dpi"] = (int)dpi,
                ["desktop"] = new Dictionary<string, object?>
                {
                    ["locked"] = lockState is not null,
                    ["reason"] = lockState,
                    ["onScreenVisible"] = lockState is null,
                    ["note"] = lockState is null
                        ? "the session is interactive, so the layered window was composited to the real desktop and screenshot.png shows it"
                        : "the session is not showing a normal desktop; the offscreen overlay.png is still the exact layer that was presented, but screenshot.png and WindowFromPoint cannot show the demo on a visible desktop",
                },
                ["selection"] = new Dictionary<string, object?>
                {
                    ["rect"] = selection.ToString(),
                    ["widthPx"] = selection.Width,
                    ["heightPx"] = selection.Height,
                    ["rectangleCount"] = rectangleCount,
                },
                // Copied from the same plan selection.json was written from, so
                // the two documents agree by construction rather than by
                // coincidence.
                ["sizing"] = plan.ToMetricsSizing(),
                ["sprite"] = plan.ToMetricsSprite(spritePath, spriteSource),
                ["placement"] = plan.ToMetricsPlacement(),
                ["frames"] = new Dictionary<string, object?>
                {
                    ["count"] = frames,
                    ["requestedSeconds"] = seconds,
                    ["fps"] = Round(frames / Math.Max(clock.Elapsed.TotalSeconds, 0.001)),
                    ["firstFrameIncludingShowAndFlushMs"] = Round(firstFrame[0]),
                    ["frameP50Ms"] = frameTimes.Count == 0 ? 0 : Round(OverlayProbe.Percentile(frameTimes, 50)),
                    ["frameP95Ms"] = frameTimes.Count == 0 ? 0 : Round(OverlayProbe.Percentile(frameTimes, 95)),
                    ["frameMaxMs"] = frameTimes.Count == 0 ? 0 : Round(frameTimes.Max()),
                },
                ["halo"] = new Dictionary<string, object?>
                {
                    ["inflatePx"] = HaloInflatePx,
                    ["strokeCount"] = HaloStrokeCount,
                    ["premultipliedChannelOverAlphaPixels"] = OverlayPainter.CountPremultipliedViolations(surface),
                    ["cornerAlpha"] = new[]
                    {
                        (int)OverlayPainter.AlphaAt(surface, 0, 0),
                        (int)OverlayPainter.AlphaAt(surface, surface.Width - 1, 0),
                        (int)OverlayPainter.AlphaAt(surface, 0, surface.Height - 1),
                        (int)OverlayPainter.AlphaAt(surface, surface.Width - 1, surface.Height - 1),
                    },
                    ["haloEdgeAlpha"] = (int)OverlayPainter.AlphaAt(surface, (int)haloLocal.Left + 1, (int)haloLocal.MidY),
                    ["spriteInk"] = AlphaStats(surface, spriteInkLocal),
                    ["hitTestInvocations"] = Volatile.Read(ref _hitTestCount),
                },
                ["windowFlags"] = flags,
                ["clickThrough"] = clickThrough,
                ["foreground"] = new Dictionary<string, object?>
                {
                    ["before"] = foregroundAtStart,
                    ["after"] = foregroundAfter,
                    ["pidBefore"] = beforePid,
                    ["pidAfter"] = afterPid,
                    ["pidUnchanged"] = beforePid == afterPid,
                    ["samples"] = foregroundSamples,
                    ["caveat"] = targetHwnd == 0
                        ? "no target window was recorded"
                        : "the target window lives in this process during --self-test, so an unchanged PID proves the overlay did not take the foreground, not that it could not have taken it from another application",
                },
                ["outputs"] = new Dictionary<string, object?>
                {
                    ["overlayPng"] = overlayPath,
                    ["screenshotPng"] = Path.Exists(screenshotPath) ? Path.GetFullPath(screenshotPath) : null,
                },
            };
        }
        finally
        {
            OverlayNativeMethods.SelectObject(memoryDc, previousObject);
            OverlayNativeMethods.DeleteObject(dib);
            OverlayNativeMethods.DeleteDC(memoryDc);
            OverlayNativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
            OverlayNativeMethods.DestroyWindow(hwnd);
            surface.Dispose();
        }
    }

    private const int HaloStrokeCount = 3;

    private static readonly SKColor Accent = new(0x3B, 0x82, 0xF6);

    /// <summary>Paints one frame: breathing halo, then the sprite.</summary>
    private static void Paint(SKBitmap surface, SKRect halo, SKRect sprite, SKImage? image, double phase)
    {
        using var canvas = new SKCanvas(surface);
        canvas.Clear(SKColors.Transparent);

        var breath = 0.5 + (0.5 * Math.Sin(phase * Math.PI * 2));

        // Outer glow: wide, faint strokes that fade outwards. This is the part
        // a person reads as "something is highlighted here".
        using var glow = new SKPaint
        {
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 12,
        };

        for (var i = 0; i < 4; i++)
        {
            glow.Color = Accent.WithAlpha((byte)(0x14 + (0x10 * i)));
            var inflate = 2 + (i * 4);
            canvas.DrawRoundRect(SKRect.Inflate(halo, inflate, inflate), 20, 20, glow);
        }

        // Crisp inner strokes, same three-stroke construction as route B.
        using var stroke = new SKPaint
        {
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
        };

        for (var i = 0; i < HaloStrokeCount; i++)
        {
            stroke.StrokeWidth = 8 - (2 * i);
            stroke.Color = Accent.WithAlpha((byte)(0x40 + (0x40 * i) + (int)(0x20 * breath)));
            canvas.DrawRoundRect(SKRect.Inflate(halo, -(i * 5), -(i * 5)), 18 - (i * 4), 18 - (i * 4), stroke);
        }

        if (image is null)
        {
            using var placeholder = new SKPaint { IsAntialias = true, Color = Accent.WithAlpha(0xE0) };
            canvas.DrawOval(sprite, placeholder);
            return;
        }

        using var paint = new SKPaint { IsAntialias = true };
        canvas.DrawImage(image, sprite, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), paint);
    }

    private static Dictionary<string, object?> ProbeClickThrough(
        IntPtr overlayHwnd,
        PhysicalRect window,
        PhysicalRect selection,
        SpritePlacementRect placement,
        int targetHwnd)
    {
        var points = new (string Name, int X, int Y)[]
        {
            ("spriteCentre", placement.Left + (placement.Width / 2), placement.Top + (placement.Height / 2)),
            ("haloLeftEdge", selection.Left - 4, selection.Top + (selection.Height / 2)),
            ("haloTopEdge", selection.Left + (selection.Width / 2), selection.Top - 4),
            ("windowMargin", window.Left + 2, window.Top + 2),
        };

        var results = new List<Dictionary<string, object?>>(points.Length);
        var overlayHit = 0;

        foreach (var point in points)
        {
            var fromPoint = OverlayNativeMethods.WindowFromPoint(new OverlayNativeMethods.POINT(point.X, point.Y));
            if (fromPoint == overlayHwnd)
            {
                overlayHit++;
            }

            results.Add(new Dictionary<string, object?>
            {
                ["name"] = point.Name,
                ["x"] = point.X,
                ["y"] = point.Y,
                ["windowFromPoint"] = fromPoint.ToInt64(),
                ["isOverlay"] = fromPoint == overlayHwnd,
                ["isTargetWindow"] = fromPoint == new IntPtr(targetHwnd),
            });
        }

        var direct = OverlayProbe.DirectHitTest(
            overlayHwnd,
            selection.Left + (selection.Width / 2),
            selection.Top + (selection.Height / 2));

        return new Dictionary<string, object?>
        {
            ["windowFromPoint"] = results.ToArray(),
            ["windowFromPointOverlayHits"] = overlayHit,
            ["directHitTest"] = direct,
            ["isTransparent"] = (bool)direct["isTransparent"]! && overlayHit == 0,
        };
    }

    /// <summary>Alpha coverage of a region, so "the sprite was drawn" is measured, not assumed.</summary>
    private static Dictionary<string, object?> AlphaStats(SKBitmap bitmap, SKRect region)
    {
        var left = Math.Max(0, (int)Math.Floor(region.Left));
        var top = Math.Max(0, (int)Math.Floor(region.Top));
        var right = Math.Min(bitmap.Width, (int)Math.Ceiling(region.Right));
        var bottom = Math.Min(bitmap.Height, (int)Math.Ceiling(region.Bottom));

        var max = 0;
        var nonZero = 0;
        var total = 0;

        for (var y = top; y < bottom; y++)
        {
            for (var x = left; x < right; x++)
            {
                var alpha = bitmap.GetPixel(x, y).Alpha;
                total++;
                if (alpha > 0)
                {
                    nonZero++;
                    if (alpha > max)
                    {
                        max = alpha;
                    }
                }
            }
        }

        return new Dictionary<string, object?>
        {
            ["maxAlpha"] = max,
            ["nonZeroAlphaPixels"] = nonZero,
            ["pixels"] = total,
            ["coverage"] = total == 0 ? 0 : Round((double)nonZero / total),
        };
    }

    private static PhysicalRect Union(PhysicalRect a, PhysicalRect b)
    {
        var left = Math.Min(a.Left, b.Left);
        var top = Math.Min(a.Top, b.Top);
        var right = Math.Max(a.Right, b.Right);
        var bottom = Math.Max(a.Bottom, b.Bottom);
        return new PhysicalRect(left, top, right - left, bottom - top);
    }

    private static PhysicalRect Inflate(PhysicalRect rect, int amount) => new(
        rect.Left - amount,
        rect.Top - amount,
        rect.Width + (2 * amount),
        rect.Height + (2 * amount));

    private static SKRect ToLocal(PhysicalRect rect, PhysicalRect origin) => new(
        rect.Left - origin.Left,
        rect.Top - origin.Top,
        rect.Left - origin.Left + rect.Width,
        rect.Top - origin.Top + rect.Height);

    private static SKImage? LoadSprite(string? path)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
        {
            return null;
        }

        using var data = SKData.Create(path);
        return SKImage.FromEncodedData(data)
            ?? throw new InvalidOperationException($"Could not load the sprite image at '{path}'.");
    }

    private static void CopyToDib(SKBitmap surface, IntPtr dibBits)
    {
        var width = surface.Width;
        var height = surface.Height;
        var sourceStride = surface.RowBytes;
        var dibStride = width * 4;
        var row = new byte[Math.Max(sourceStride, dibStride)];

        for (var y = 0; y < height; y++)
        {
            Marshal.Copy(IntPtr.Add(surface.GetPixels(), y * sourceStride), row, 0, sourceStride);
            Marshal.Copy(row, 0, IntPtr.Add(dibBits, y * dibStride), dibStride);
        }
    }

    private static double Round(double value) => Math.Round(value, 3, MidpointRounding.AwayFromZero);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        switch (msg)
        {
            case OverlayNativeMethods.WM_NCHITTEST:
                _ = Interlocked.Increment(ref _hitTestCount);
                return new IntPtr(OverlayNativeMethods.HTTRANSPARENT);

            case 0x0014: // WM_ERASEBKGND
                return new IntPtr(1);

            default:
                return OverlayNativeMethods.DefWindowProc(hWnd, msg, wParam, lParam);
        }
    }

    private static unsafe void EnsureClass()
    {
        if (_classRegistered)
        {
            return;
        }

        fixed (char* className = ClassName)
        {
            var wc = new OverlayNativeMethods.WNDCLASSEXW
            {
                cbSize = (uint)sizeof(OverlayNativeMethods.WNDCLASSEXW),
                style = 0,
                lpfnWndProc = (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, IntPtr, IntPtr>)&WndProc,
                hInstance = OverlayNativeMethods.GetModuleHandle(IntPtr.Zero),
                hbrBackground = IntPtr.Zero,
                lpszClassName = (IntPtr)className,
            };

            if (OverlayNativeMethods.RegisterClassEx(&wc) == 0)
            {
                throw new InvalidOperationException(
                    $"RegisterClassEx failed for '{ClassName}' (Win32 error {Marshal.GetLastWin32Error()}).");
            }
        }

        _classRegistered = true;
    }
}
