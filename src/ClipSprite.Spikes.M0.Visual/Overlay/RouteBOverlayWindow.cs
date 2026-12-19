using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using ClipSprite.Platform.Windows.Overlay;
using SkiaSharp;

namespace ClipSprite.Spikes.M0.Visual.Overlay;

/// <summary>
/// Route B: a raw Win32 popup painted with <c>UpdateLayeredWindow</c>.
/// </summary>
/// <remarks>
/// <para>
/// SkiaSharp draws premultiplied BGRA into a top-down DIB section, and USER32
/// composites it with per-pixel alpha. Nothing in this route initialises WPF:
/// that is the point of comparing it against route A.
/// </para>
/// <para>
/// Everything runs on the calling (STA) thread. <c>UpdateLayeredWindow</c> must
/// be called on the thread that owns the window, and the window has no message
/// pump other than the explicit one this class drives.
/// </para>
/// </remarks>
internal static class RouteBOverlayWindow
{
    private const string ClassName = "ClipSpriteSpikesOverlayB";

    private static bool _classRegistered;

    internal static Dictionary<string, object?> Run(OverlayRunConfig config, BackdropWindow backdrop)
    {
        var target = OverlayRunConfig.TargetOnPrimaryMonitor(config.TargetWidth, config.TargetHeight);
        var placed = OverlayGeometry.Place(target.Left, target.Top, target.Width, target.Height, config.HaloInflatePx);

        EnsureClass();

        var foregroundAtStart = OverlayProbe.ReadForeground("at-start");

        var hwnd = OverlayNativeMethods.CreateWindowEx(
            OverlayNativeMethods.WS_EX_LAYERED
                | OverlayNativeMethods.WS_EX_TRANSPARENT
                | OverlayNativeMethods.WS_EX_TOOLWINDOW
                | OverlayNativeMethods.WS_EX_TOPMOST
                | OverlayNativeMethods.WS_EX_NOACTIVATE,
            ClassName,
            "ClipSprite overlay (route B)",
            OverlayNativeMethods.WS_POPUP,
            placed.Left,
            placed.Top,
            placed.Width,
            placed.Height,
            IntPtr.Zero,
            IntPtr.Zero,
            OverlayNativeMethods.GetModuleHandle(IntPtr.Zero),
            IntPtr.Zero);

        if (hwnd == IntPtr.Zero)
        {
            throw new InvalidOperationException(
                $"CreateWindowEx failed for the route B overlay (Win32 error {Marshal.GetLastWin32Error()}).");
        }

        var dpi = OverlayNativeMethods.GetDpiForWindow(hwnd);
        var surface = OverlayPainter.CreateSurface(placed.Width, placed.Height);

        var screenDc = OverlayNativeMethods.GetDC(IntPtr.Zero);
        var memoryDc = OverlayNativeMethods.CreateCompatibleDC(screenDc);
        var info = new OverlayNativeMethods.BITMAPINFO
        {
            bmiHeader = new OverlayNativeMethods.BITMAPINFOHEADER
            {
                biSize = (uint)Marshal.SizeOf<OverlayNativeMethods.BITMAPINFOHEADER>(),
                biWidth = placed.Width,
                biHeight = -placed.Height,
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
            throw new InvalidOperationException("CreateDIBSection failed for the route B overlay surface.");
        }

        var previousObject = OverlayNativeMethods.SelectObject(memoryDc, dib);

        try
        {
            using var spriteImage = LoadSprite(config.SpritePath);

            void Present(double phase)
            {
                OverlayPainter.Render(surface, config.TargetWidth, config.TargetHeight, phase, spriteImage);
                CopyToDib(surface, dibBits);

                var destination = new OverlayNativeMethods.POINT(placed.Left, placed.Top);
                var size = new OverlayNativeMethods.SIZE(placed.Width, placed.Height);
                var source = new OverlayNativeMethods.POINT(0, 0);
                var blend = new OverlayNativeMethods.BLENDFUNCTION
                {
                    BlendOp = OverlayNativeMethods.AC_SRC_OVER,
                    BlendFlags = 0,
                    SourceConstantAlpha = 255,
                    AlphaFormat = OverlayNativeMethods.AC_SRC_ALPHA,
                };

                var ok = OverlayNativeMethods.UpdateLayeredWindow(
                    hwnd,
                    screenDc,
                    ref destination,
                    ref size,
                    memoryDc,
                    ref source,
                    0,
                    ref blend,
                    OverlayNativeMethods.ULW_ALPHA);

                if (!ok)
                {
                    throw new InvalidOperationException(
                        $"UpdateLayeredWindow failed (Win32 error {Marshal.GetLastWin32Error()}).");
                }
            }

            // Warm up: first UpdateLayeredWindow pays for DWM surface creation.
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
            OverlayNativeMethods.PumpMessages(250);

            var workingSetAfterWarmup = OverlayProbe.WorkingSetMb();

            // Everything from here to the end of the frame-rate loop is observed
            // by a sampler on another thread, so "the overlay never became the
            // foreground window" is a measurement over the whole run rather
            // than a comparison of two instants.
            var foregroundWatch = new OverlayProbe.ForegroundWatch(hwnd);
            foregroundWatch.Start();

            // First-frame latency: hide, present, show, wait for DWM to compose.
            var samples = new List<double>(config.Samples);
            for (var i = 0; i < config.Samples; i++)
            {
                OverlayNativeMethods.ShowWindow(hwnd, OverlayNativeMethods.SW_HIDE);
                OverlayNativeMethods.PumpMessages(80);

                var stopwatch = Stopwatch.StartNew();
                Present(i * 0.05);
                OverlayNativeMethods.ShowWindow(hwnd, OverlayNativeMethods.SW_SHOWNOACTIVATE);
                _ = OverlayNativeMethods.DwmFlush();
                stopwatch.Stop();

                samples.Add(stopwatch.Elapsed.TotalMilliseconds);
            }

            // Steady-state frame rate: present and synchronise to composition.
            var frameWatch = Stopwatch.StartNew();
            var frames = 0;
            while (frameWatch.Elapsed.TotalSeconds < config.Seconds)
            {
                Present(frames * 0.03);
                _ = OverlayNativeMethods.DwmFlush();
                frames++;
            }

            frameWatch.Stop();
            var fps = frames / frameWatch.Elapsed.TotalSeconds;

            OverlayNativeMethods.PumpMessages(120);
            var workingSetAfterRender = OverlayProbe.WorkingSetMb();

            // Evidence capture while the window is still on screen, and the
            // analysis of that same composite.
            var screenshotPath = Path.Combine(config.OutDir, "overlay-route-b-screen.png");
            IReadOnlyList<int> scanLevels;
            using (var capture = ScreenCapture.Capture(placed))
            {
                OverlayPainter.SavePng(capture, screenshotPath);

                // A vertical line through the middle of the window crosses the
                // top halo; over the constant backdrop each stroke alpha shows
                // as its own luminance, so the count is the gradient evidence.
                scanLevels = ScreenCapture.DistinctLumaLevels(capture, placed.Width / 2, 0, 60);
            }

            var offscreenPath = Path.Combine(config.OutDir, "overlay-route-b-offscreen.png");
            OverlayPainter.SavePng(surface, offscreenPath);

            var premultipliedViolations = OverlayPainter.CountPremultipliedViolations(surface);
            var corners = new int[]
            {
                OverlayPainter.AlphaAt(surface, 0, 0),
                OverlayPainter.AlphaAt(surface, surface.Width - 1, 0),
                OverlayPainter.AlphaAt(surface, 0, surface.Height - 1),
                OverlayPainter.AlphaAt(surface, surface.Width - 1, surface.Height - 1),
            };

            var spriteRadius = (Math.Min(config.TargetWidth, config.TargetHeight) / 2) - 40;
            var spriteCx = surface.Width / 2;
            var spriteCy = surface.Height / 2;
            var spriteBoxCornerAlpha = OverlayPainter.AlphaAt(
                surface, spriteCx - spriteRadius + 2, spriteCy - spriteRadius + 2);

            var clickProbe = config.ClickProbe
                ? OverlayProbe.ClickThrough(hwnd, backdrop, placed, 0)
                : null;

            // Read the window state while the window is still shown: IsVisible
            // and the Alt+Tab candidacy both depend on it.
            var windowFlags = OverlayProbe.ReadWindowFlags(hwnd);
            var directHitTest = OverlayProbe.DirectHitTest(
                hwnd,
                placed.Left + (placed.Width / 2),
                placed.Top + (placed.Height / 2));

            OverlayNativeMethods.PumpMessages(150);
            var foregroundAfterRun = OverlayProbe.ReadForeground("after-run");
            var foregroundSamples = foregroundWatch.Result();
            foregroundWatch.Dispose();

            OverlayNativeMethods.ShowWindow(hwnd, OverlayNativeMethods.SW_HIDE);
            OverlayNativeMethods.PumpMessages(80);

            var result = new Dictionary<string, object?>
            {
                ["route"] = "b",
                ["routeDescription"] = "Win32 popup + UpdateLayeredWindow + SkiaSharp premultiplied BGRA DIB",
                ["usesWpf"] = false,
                ["targetRect"] = target.ToString(),
                ["placedRect"] = placed.ToString(),
                ["dpi"] = (int)dpi,
                ["scale"] = dpi / 96.0,
                ["tier"] = null,
                ["tierNote"] = "route B never initialises WPF's media system, so RenderCapability.Tier is not part of this route",
                ["firstFrameSamplesMs"] = samples.ToArray(),
                ["firstFrameP50Ms"] = Round(OverlayProbe.Percentile(samples, 50)),
                ["firstFrameP95Ms"] = Round(OverlayProbe.Percentile(samples, 95)),
                ["firstFrameMaxMs"] = Round(samples.Max()),
                ["firstFrameStopCondition"] = "Stopwatch from just before UpdateLayeredWindow+ShowWindow(SW_SHOWNOACTIVATE) to after DwmFlush returns",
                ["fps"] = Round(fps),
                ["fpsFrames"] = frames,
                ["fpsElapsedSeconds"] = Round(frameWatch.Elapsed.TotalSeconds),
                ["workingSetMbAfterWarmup"] = Round(workingSetAfterWarmup),
                ["workingSetMbAfterRender"] = Round(workingSetAfterRender),
                ["foregroundPidBefore"] = foregroundAtStart["pid"],
                ["foregroundPidAfter"] = foregroundAfterRun["pid"],
                ["foregroundPidUnchanged"] = (uint)foregroundAtStart["pid"]! == (uint)foregroundAfterRun["pid"]!,
                ["foregroundBefore"] = foregroundAtStart,
                ["foregroundAfter"] = foregroundAfterRun,
                ["foregroundSamples"] = foregroundSamples,
                ["windowFlags"] = windowFlags,
                ["directHitTest"] = directHitTest,
                ["clickThrough"] = clickProbe,
                ["screenshotPng"] = screenshotPath,
                ["offscreenPng"] = offscreenPath,
                ["spritePng"] = string.IsNullOrEmpty(config.SpritePath) ? null : Path.GetFullPath(config.SpritePath),
                ["spriteSource"] = string.IsNullOrEmpty(config.SpritePath)
                    ? "built-in placeholder (radial-gradient circle)"
                    : "decoded sprite drawn from its PNG",
                ["halo"] = new Dictionary<string, object?>
                {
                    ["strokeCount"] = OverlayPainter.HaloStrokeCount,
                    ["screenScanlineDistinctLumaLevels"] = scanLevels,
                    ["surfaceCornerAlpha"] = corners,
                    ["premultipliedChannelOverAlphaPixels"] = premultipliedViolations,
                    ["spriteBoundingBoxCornerAlpha"] = spriteBoxCornerAlpha,
                    ["spriteCentreAlpha"] = OverlayPainter.AlphaAt(surface, spriteCx, spriteCy),
                },
                ["notes"] = new List<string>
                {
                    "The offscreen bitmap is declared premultiplied from the start; UpdateLayeredWindow with AC_SRC_ALPHA would otherwise composite dark fringes.",
                    "Frame rendering happens on the same thread that presents, so the FPS figure includes the SkiaSharp draw cost.",
                    "The frame-rate figure is vsync-bound: every frame ends in DwmFlush, so it tracks the display refresh rate rather than the render cost.",
                },
            };

            return result;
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

    /// <summary>Loads the PNG the overlay should present, or null for the built-in placeholder.</summary>
    private static SKImage? LoadSprite(string? path)
    {
        if (string.IsNullOrEmpty(path))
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
            // Click-through is enforced here and not by pixel alpha: the halo
            // strokes are opaque, so a mouse over the halo would otherwise hit
            // this window even though the surrounding pixels are transparent.
            case OverlayNativeMethods.WM_NCHITTEST:
                _ = Interlocked.Increment(ref OverlayProbe.NchitTestHits);
                return new IntPtr(OverlayNativeMethods.HTTRANSPARENT);

            case OverlayNativeMethods.WM_LBUTTONDOWN:
            case OverlayNativeMethods.WM_LBUTTONUP:
            case OverlayNativeMethods.WM_LBUTTONDBLCLK:
                BackdropWindow.ClicksReachingOverlay++;
                return IntPtr.Zero;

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
