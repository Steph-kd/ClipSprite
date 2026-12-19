using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ClipSprite.Platform.Windows.Overlay;
using SkiaSharp;

namespace ClipSprite.Spikes.M0.Visual.Overlay;

/// <summary>
/// Route A: a WPF window with <c>AllowsTransparency="True"</c>.
/// </summary>
/// <remarks>
/// <para>
/// The window is a normal WPF <see cref="Window"/>; WPF itself creates a
/// layered window and pushes the composited content to DWM, which is what makes
/// this route quick to build and what makes its per-pixel alpha and DPI
/// behaviour a matter of WPF's implementation rather than ours.
/// </para>
/// <para>
/// The measured frames are produced by re-rendering the SkiaSharp surface and
/// copying it into a <see cref="WriteableBitmap"/>, so the figure includes the
/// draw cost on the UI thread. Both routes pay that cost, which keeps the
/// comparison about the presentation path.
/// </para>
/// </remarks>
internal static class RouteAOverlayWindow
{
    /// <summary>
    /// Kept in a static field so the delegate outlives the call that installs
    /// it; a local lambda would be collectable while WPF still holds the
    /// function pointer.
    /// </summary>
    private static readonly HwndSourceHook OverlayHook = Hook;

    internal static Dictionary<string, object?> Run(OverlayRunConfig config, BackdropWindow backdrop)
    {
        var target = OverlayRunConfig.TargetOnPrimaryMonitor(config.TargetWidth, config.TargetHeight);
        var placed = OverlayGeometry.Place(target.Left, target.Top, target.Width, target.Height, config.HaloInflatePx);

        var foregroundAtStart = OverlayProbe.ReadForeground("at-start");

        var surface = OverlayPainter.CreateSurface(placed.Width, placed.Height);
        OverlayPainter.Render(surface, config.TargetWidth, config.TargetHeight, 0);

        var image = new Image { Stretch = Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);

        var window = new Window
        {
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            ShowActivated = false,
            ShowInTaskbar = false,
            Focusable = false,
            ResizeMode = ResizeMode.NoResize,
            Topmost = true,
            Background = Brushes.Transparent,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Content = image,
            Width = 1,
            Height = 1,
            Left = 0,
            Top = 0,
        };

        window.SourceInitialized += OnSourceInitialized;

        // Shown at 1x1 over the primary monitor purely to learn that monitor's
        // DPI, which is what the real geometry has to be expressed in. Per
        // Monitor V2 means the answer depends on where the window is.
        window.Show();

        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero)
        {
            throw new InvalidOperationException("The WPF window has no HWND after Show().");
        }

        var dpi = OverlayNativeMethods.GetDpiForWindow(hwnd);
        var tier = RenderCapability.Tier >> 16;
        var scale = dpi / 96.0;

        var writeable = new WriteableBitmap(placed.Width, placed.Height, dpi, dpi, PixelFormats.Pbgra32, null);
        CopyInto(writeable, surface);
        image.Source = writeable;

        window.Left = placed.Left / scale;
        window.Top = placed.Top / scale;
        window.Width = placed.Width / scale;
        window.Height = placed.Height / scale;
        window.UpdateLayout();
        _ = PumpFrames(2, 300);

        var workingSetAfterWarmup = OverlayProbe.WorkingSetMb();

        // Sampled across the whole run, not just before and after: a window can
        // take focus briefly and hand it back without either reading noticing.
        var foregroundWatch = new OverlayProbe.ForegroundWatch(hwnd);
        foregroundWatch.Start();

        // First-frame latency. Stop is the first CompositionTarget.Rendering
        // tick after Show(), which is when WPF has produced the frame; the
        // matching route B stop is DwmFlush after UpdateLayeredWindow.
        var samples = new List<double>(config.Samples);
        for (var i = 0; i < config.Samples; i++)
        {
            window.Hide();
            _ = PumpFrames(3, 120);

            OverlayPainter.Render(surface, config.TargetWidth, config.TargetHeight, i * 0.05);
            CopyInto(writeable, surface);

            var stopwatch = Stopwatch.StartNew();
            window.Show();
            _ = PumpFrames(1, 800);
            stopwatch.Stop();

            samples.Add(stopwatch.Elapsed.TotalMilliseconds);
        }

        var (frames, elapsedSeconds) = RunRenderedLoop(config, surface, writeable);
        var workingSetAfterRender = OverlayProbe.WorkingSetMb();

        var screenshotPath = Path.Combine(config.OutDir, "overlay-route-a-screen.png");
        IReadOnlyList<int> scanLevels;
        using (var capture = ScreenCapture.Capture(placed))
        {
            OverlayPainter.SavePng(capture, screenshotPath);
            scanLevels = ScreenCapture.DistinctLumaLevels(capture, placed.Width / 2, 0, 60);
        }

        var offscreenPath = Path.Combine(config.OutDir, "overlay-route-a-offscreen.png");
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

        // Read every pixel-derived figure before the surface is disposed; the
        // bitmap's memory belongs to Skia and reading it afterwards faults.
        var spriteBoxCornerAlpha = OverlayPainter.AlphaAt(surface, spriteCx - spriteRadius + 2, spriteCy - spriteRadius + 2);
        var spriteCentreAlpha = OverlayPainter.AlphaAt(surface, spriteCx, spriteCy);

        var clickProbe = config.ClickProbe
            ? OverlayProbe.ClickThrough(hwnd, backdrop, placed, 0)
            : null;

        // Read the window state while the window is still shown: IsVisible and
        // the Alt+Tab candidacy both depend on it.
        var flags = OverlayProbe.ReadWindowFlags(hwnd);
        var directHitTest = OverlayProbe.DirectHitTest(
            hwnd,
            placed.Left + (placed.Width / 2),
            placed.Top + (placed.Height / 2));
        var actualBounds = ReadActualBounds(hwnd);

        _ = PumpFrames(3, 300);
        var foregroundAfterRun = OverlayProbe.ReadForeground("after-run");
        var foregroundSamples = foregroundWatch.Result();
        foregroundWatch.Dispose();

        window.Hide();
        window.Close();
        surface.Dispose();

        return new Dictionary<string, object?>
        {
            ["route"] = "a",
            ["routeDescription"] = "WPF Window with AllowsTransparency=True, ShowActivated=False",
            ["usesWpf"] = true,
            ["targetRect"] = target.ToString(),
            ["placedRect"] = placed.ToString(),
            ["actualWindowRectAfterPlacement"] = actualBounds,
            ["dpi"] = (int)dpi,
            ["scale"] = dpi / 96.0,
            ["tier"] = tier,
            ["tierText"] = tier switch
            {
                0 => "0 - software rendering only",
                1 => "1 - partial hardware acceleration",
                2 => "2 - full hardware acceleration",
                _ => "unknown",
            },
            ["firstFrameSamplesMs"] = samples.ToArray(),
            ["firstFrameP50Ms"] = Round(OverlayProbe.Percentile(samples, 50)),
            ["firstFrameP95Ms"] = Round(OverlayProbe.Percentile(samples, 95)),
            ["firstFrameMaxMs"] = Round(samples.Max()),
            ["firstFrameStopCondition"] = "Stopwatch from just before Window.Show() to the next CompositionTarget.Rendering tick",
            ["fps"] = Round(frames / elapsedSeconds),
            ["fpsFrames"] = frames,
            ["fpsElapsedSeconds"] = Round(elapsedSeconds),
            ["workingSetMbAfterWarmup"] = Round(workingSetAfterWarmup),
            ["workingSetMbAfterRender"] = Round(workingSetAfterRender),
            ["foregroundPidBefore"] = foregroundAtStart["pid"],
            ["foregroundPidAfter"] = foregroundAfterRun["pid"],
            ["foregroundPidUnchanged"] = (uint)foregroundAtStart["pid"]! == (uint)foregroundAfterRun["pid"]!,
            ["foregroundBefore"] = foregroundAtStart,
            ["foregroundAfter"] = foregroundAfterRun,
            ["foregroundSamples"] = foregroundSamples,
            ["windowFlags"] = flags,
            ["directHitTest"] = directHitTest,
            ["clickThrough"] = clickProbe,
            ["screenshotPng"] = screenshotPath,
            ["offscreenPng"] = offscreenPath,
            ["halo"] = new Dictionary<string, object?>
            {
                ["strokeCount"] = OverlayPainter.HaloStrokeCount,
                ["screenScanlineDistinctLumaLevels"] = scanLevels,
                ["surfaceCornerAlpha"] = corners,
                ["premultipliedChannelOverAlphaPixels"] = premultipliedViolations,
                ["spriteBoundingBoxCornerAlpha"] = spriteBoxCornerAlpha,
                ["spriteCentreAlpha"] = spriteCentreAlpha,
            },
            ["notes"] = new List<string>
            {
                "AllowsTransparency=True makes WPF render this window through its own layered-window path, so per-pixel alpha and DPI scaling are WPF's, not ours.",
                "RenderCapability.Tier is read after the window exists; with AllowsTransparency WPF may fall back to software composition for this window.",
            },
        };
    }

    private static string ReadActualBounds(IntPtr hwnd)
    {
        if (!OverlayNativeMethods.GetWindowRect(hwnd, out var rect))
        {
            return "unavailable";
        }

        return new PhysicalRect(
            rect.Left,
            rect.Top,
            rect.Right - rect.Left,
            rect.Bottom - rect.Top).ToString();
    }

    private static void OnSourceInitialized(object? sender, EventArgs e)
    {
        if (sender is not Window window)
        {
            return;
        }

        var hwnd = new WindowInteropHelper(window).Handle;

        // AllowsTransparency already applies WS_EX_LAYERED. The rest is what
        // keeps the overlay out of Alt+Tab, off the taskbar and out of the way
        // of focus.
        var exStyle = OverlayNativeMethods.ReadExtendedStyle(hwnd);
        exStyle |= OverlayNativeMethods.WS_EX_LAYERED
            | OverlayNativeMethods.WS_EX_TRANSPARENT
            | OverlayNativeMethods.WS_EX_TOOLWINDOW
            | OverlayNativeMethods.WS_EX_TOPMOST
            | OverlayNativeMethods.WS_EX_NOACTIVATE;

        _ = OverlayNativeMethods.SetWindowLongPtr(hwnd, OverlayNativeMethods.GWL_EXSTYLE, new IntPtr(exStyle));

        HwndSource.FromHwnd(hwnd)?.AddHook(OverlayHook);
    }

    private static IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == OverlayNativeMethods.WM_NCHITTEST)
        {
            _ = Interlocked.Increment(ref OverlayProbe.NchitTestHits);
            handled = true;
            return new IntPtr(OverlayNativeMethods.HTTRANSPARENT);
        }

        return IntPtr.Zero;
    }

    /// <summary>
    /// Pumps the dispatcher until <paramref name="count"/> rendering ticks have
    /// happened or <paramref name="timeoutMs"/> elapses.
    /// </summary>
    /// <remarks>
    /// The timeout is not optional: with the window hidden WPF has nothing to
    /// render and raises no ticks at all, so waiting for one would hang.
    /// </remarks>
    private static int PumpFrames(int count, int timeoutMs)
    {
        var frame = new DispatcherFrame();
        var seen = 0;
        var elapsed = Stopwatch.StartNew();

        void OnRender(object? sender, EventArgs e)
        {
            seen++;
            if (seen >= count)
            {
                frame.Continue = false;
            }
        }

        CompositionTarget.Rendering += OnRender;

        var guard = new DispatcherTimer(
            TimeSpan.FromMilliseconds(25),
            DispatcherPriority.Send,
            (_, _) =>
            {
                if (elapsed.ElapsedMilliseconds >= timeoutMs)
                {
                    frame.Continue = false;
                }
            },
            Dispatcher.CurrentDispatcher);

        guard.Start();
        Dispatcher.PushFrame(frame);
        guard.Stop();
        CompositionTarget.Rendering -= OnRender;

        return seen;
    }

    /// <summary>
    /// Renders for the configured number of seconds and reports how many frames
    /// the compositor actually took.
    /// </summary>
    private static (int Frames, double Seconds) RunRenderedLoop(
        OverlayRunConfig config,
        SKBitmap surface,
        WriteableBitmap target)
    {
        var frame = new DispatcherFrame();
        var frames = 0;
        var elapsed = Stopwatch.StartNew();

        void OnRender(object? sender, EventArgs e)
        {
            frames++;
            OverlayPainter.Render(surface, config.TargetWidth, config.TargetHeight, frames * 0.03);
            CopyInto(target, surface);

            if (elapsed.Elapsed.TotalSeconds >= config.Seconds)
            {
                frame.Continue = false;
            }
        }

        CompositionTarget.Rendering += OnRender;

        // Safety valve: if rendering ever stops being requested the loop would
        // otherwise never exit, and a hung spike is worse than a wrong number.
        var guard = new DispatcherTimer(
            TimeSpan.FromSeconds(config.Seconds + 10),
            DispatcherPriority.Send,
            (_, _) => frame.Continue = false,
            Dispatcher.CurrentDispatcher);

        guard.Start();
        Dispatcher.PushFrame(frame);
        guard.Stop();
        CompositionTarget.Rendering -= OnRender;
        elapsed.Stop();

        return (frames, elapsed.Elapsed.TotalSeconds);
    }

    private static void CopyInto(WriteableBitmap target, SKBitmap source)
    {
        var size = source.RowBytes * source.Height;
        target.WritePixels(
            new Int32Rect(0, 0, source.Width, source.Height),
            source.GetPixels(),
            size,
            source.RowBytes);
    }

    private static double Round(double value) => Math.Round(value, 3, MidpointRounding.AwayFromZero);
}
