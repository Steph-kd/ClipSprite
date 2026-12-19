using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using ClipSprite.Platform.Windows.Overlay;
using ClipSprite.Platform.Windows.Uia;
using ClipSprite.Spikes.M0.Visual.Cli;
using ClipSprite.Spikes.M0.Visual.Overlay;
using SkiaSharp;

namespace ClipSprite.Spikes.M0.Visual.Demo;

/// <summary>
/// <c>demo-live</c>: the route B demo a person can actually watch.
/// </summary>
/// <remarks>
/// <para>
/// Three ways to get a selection, because the machine may not have one:
/// </para>
/// <list type="bullet">
/// <item><c>--self-test</c> (default): opens a real WPF TextBox with a real
/// three-line selection and reads it back through UI Automation.</item>
/// <item><c>--target-title &lt;text&gt;</c>: probes another process's focused
/// element through UI Automation. Nothing is read from that process beyond the
/// selection geometry UIA hands out.</item>
/// <item><c>--rect L,T,W,H</c>: uses an explicit rectangle, for a machine with
/// no text control on screen. The report says so; this is not evidence that the
/// probe works.</item>
/// </list>
/// </remarks>
internal static class DemoLiveScenario
{
    private const string SelfTestTitle = "ClipSprite demo target";
    private const string SelfTestText =
        "ClipSprite demo target - select these three lines.\n" +
        "The union of all three lines is the sprite baseline.\n" +
        "Nothing here is synthetic: this is a real WPF TextBox.";

    internal static int Run(CommandLineOptions options)
    {
        // Default output directory points at the current task's evidence tree.
        // The 0.2B-2 demo directory is frozen evidence and must not be rewritten
        // by a later run.
        var outDir = options.Get("out", Path.Combine(FindRepoRoot(), "artifacts", "audits", "task-0.2B-2R", "demo"));
        Directory.CreateDirectory(outDir);

        var seconds = options.GetDouble("seconds", 1.5);
        var spritePath = ResolveSprite(options.Get("sprite", string.Empty));
        var json = new JsonSerializerOptions { WriteIndented = true };

        SelectionSource source;
        SelfTestTargetWindow? selfTest = null;

        try
        {
            if (options.Has("rect"))
            {
                var parts = options.Get("rect", string.Empty).Split(',', StringSplitOptions.TrimEntries);
                if (parts.Length != 4)
                {
                    Console.Error.WriteLine("--rect needs four comma-separated integers: L,T,W,H");
                    return 2;
                }

                var rect = new PhysicalRect(
                    int.Parse(parts[0], CultureInfo.InvariantCulture),
                    int.Parse(parts[1], CultureInfo.InvariantCulture),
                    int.Parse(parts[2], CultureInfo.InvariantCulture),
                    int.Parse(parts[3], CultureInfo.InvariantCulture));

                source = SelectionSource.FromRect(rect);
            }
            else if (options.TryGet("target-title", out var title))
            {
                var target = FindWindowByTitle(title);
                if (target == IntPtr.Zero)
                {
                    Console.Error.WriteLine($"no top-level window title contains '{title}'");
                    return 3;
                }

                source = SelectionSource.Probe(target, $"target-title:{title}");
            }
            else
            {
                selfTest = SelfTestTargetWindow.Start(SelfTestTitle, SelfTestText, 0, SelfTestText.Length);

                // Give the new window a moment to finish layout and for UI
                // Automation to see its provider; the probe's own timeout is
                // 150 ms and would otherwise race the first paint.
                Thread.Sleep(600);

                source = SelectionSource.Probe(selfTest.Handle, "self-test");
            }

            if (!source.Found)
            {
                Console.Error.WriteLine(
                    $"no usable selection ({source.Reason}). Pass --rect L,T,W,H or --target-title <text>.");
                File.WriteAllText(Path.Combine(outDir, "selection.json"), JsonSerializer.Serialize(source.ToJson(null), json));
                return 4;
            }

            Console.WriteLine($"selection ({source.Mode}): {source.Rect} rectCount={source.RectangleCount} dpi={source.Dpi}");

            // The geometry plan is built once, here, before anything is written
            // or drawn: sizing, then placement, then a fit into whatever box the
            // placement produced. Both JSON documents come from this one object,
            // so "how big and where" cannot be computed twice and disagree. The
            // sprite's own dimensions are read from the file header, so the plan
            // exists before the overlay window does.
            var natural = ReadSpriteNaturalSize(spritePath);
            var plan = DemoGeometryPlan.Create(
                source.Rect,
                source.RectangleCount,
                source.Dpi,
                natural.Width,
                natural.Height,
                0,
                0,
                OverlayNativeMethods.GetSystemMetrics(OverlayNativeMethods.SM_CXSCREEN),
                OverlayNativeMethods.GetSystemMetrics(OverlayNativeMethods.SM_CYSCREEN));

            Console.WriteLine(
                $"geometry: box {plan.Placement.Rect.Width}x{plan.Placement.Rect.Height} at "
                + $"({plan.Placement.Rect.Left},{plan.Placement.Rect.Top}) "
                + $"ink {plan.Fit.Width}x{plan.Fit.Height} "
                + $"flipped={plan.Placement.Flipped} shrunk={plan.Placement.Shrunk} "
                + $"overlaps={plan.Placement.OverlapsSelection}");

            File.WriteAllText(
                Path.Combine(outDir, "selection.json"),
                JsonSerializer.Serialize(source.ToJson(plan), json));

            var metrics = DemoLiveOverlay.Run(
                source.Rect,
                source.RectangleCount,
                source.TargetWindow.ToInt64() == 0 ? 0 : (int)source.TargetWindow.ToInt64(),
                source.Dpi,
                plan,
                outDir,
                spritePath,
                source.SpriteSourceHint(spritePath),
                seconds);

            File.WriteAllText(Path.Combine(outDir, "metrics.json"), JsonSerializer.Serialize(metrics, json));

            Console.WriteLine($"overlay hwnd={metrics["overlayHwnd"]} rect={metrics["overlayWindowRect"]}");
            Console.WriteLine($"overlay.png  {Path.Combine(outDir, "overlay.png")}");
            Console.WriteLine($"screenshot   {Path.Combine(outDir, "screenshot.png")}");

            var desktop = (Dictionary<string, object?>)metrics["desktop"]!;
            if (!(bool)desktop["onScreenVisible"]!)
            {
                Console.WriteLine($"WARNING: no visible desktop - {desktop["reason"]}");
                Console.WriteLine("         overlay.png is still the presented layer; screenshot.png is black and is not evidence.");
            }

            var clickThrough = (bool)((Dictionary<string, object?>)metrics["clickThrough"]!)["isTransparent"]!;
            var foreground = (Dictionary<string, object?>)metrics["foreground"]!;
            var pidUnchanged = (bool)foreground["pidUnchanged"]!;

            Console.WriteLine($"click-through transparent={clickThrough} foregroundPidUnchanged={pidUnchanged}");

            return clickThrough ? 0 : 5;
        }
        finally
        {
            selfTest?.Dispose();
        }
    }

    /// <summary>What the demo is pointing at, and how it learned the rectangle.</summary>
    private sealed record SelectionSource(
        string Mode,
        PhysicalRect Rect,
        int RectangleCount,
        uint Dpi,
        IntPtr TargetWindow,
        bool Found,
        string? Reason,
        SelectionProbeDetail? Detail,
        string? TargetTitle)
    {
        internal static SelectionSource FromRect(PhysicalRect rect) => new(
            "rect",
            rect,
            1,
            96,
            IntPtr.Zero,
            true,
            null,
            null,
            null);

        internal static SelectionSource Probe(IntPtr hwnd, string mode)
        {
            var detail = UiaSelectionProbe.TryGetSelectionDetail(
                hwnd,
                UiaSelectionProbe.DefaultTimeout,
                CancellationToken.None);

            var dpi = hwnd == IntPtr.Zero ? 96u : OverlayNativeMethods.GetDpiForWindow(hwnd);

            if (!detail.Found)
            {
                return new SelectionSource(
                    mode,
                    default,
                    detail.RectangleCount,
                    dpi,
                    hwnd,
                    false,
                    detail.FailureReason ?? "not-found",
                    detail,
                    OverlayNativeMethods.ReadWindowTitle(hwnd));
            }

            var rect = new PhysicalRect(
                (int)Math.Round(detail.UnionLeft, MidpointRounding.AwayFromZero),
                (int)Math.Round(detail.UnionTop, MidpointRounding.AwayFromZero),
                (int)Math.Round(detail.UnionWidth, MidpointRounding.AwayFromZero),
                (int)Math.Round(detail.UnionHeight, MidpointRounding.AwayFromZero));

            return new SelectionSource(
                mode,
                rect,
                detail.RectangleCount,
                dpi,
                hwnd,
                true,
                null,
                detail,
                OverlayNativeMethods.ReadWindowTitle(hwnd));
        }

        internal string SpriteSourceHint(string? path) =>
            string.IsNullOrEmpty(path) ? "built-in placeholder (ellipse)" : $"PNG {Path.GetFileName(path)}";

        /// <summary>
        /// The <c>selection.json</c> document.
        /// </summary>
        /// <param name="plan">
        /// The geometry the demo actually used. Carried here so the delivered
        /// JSON answers the sizing and placement questions by itself, instead of
        /// leaving them only in <c>metrics.json</c>.
        /// </param>
        internal Dictionary<string, object?> ToJson(DemoGeometryPlan? plan) => new()
        {
            ["mode"] = Mode,
            ["found"] = Found,
            ["failureReason"] = Reason,
            ["rect"] = Rect.ToString(),
            ["left"] = Rect.Left,
            ["top"] = Rect.Top,
            ["width"] = Rect.Width,
            ["height"] = Rect.Height,
            ["rectangleCount"] = RectangleCount,
            ["dpi"] = (int)Dpi,
            ["targetHwnd"] = TargetWindow.ToInt64(),
            ["targetTitle"] = TargetTitle,
            ["geometry"] = plan is null ? null : plan.ToSelectionGeometryJson(),
            ["uia"] = Detail is null
                ? null
                : new Dictionary<string, object?>
                {
                    ["source"] = Detail.Source,
                    ["elapsedMicroseconds"] = Detail.ElapsedMicroseconds,
                    ["failureReason"] = Detail.FailureReason,
                    ["degenerate"] = Detail.Degenerate,
                    ["rectangles"] = Detail.Rectangles
                        .Select(r => new Dictionary<string, object?>
                        {
                            ["left"] = Math.Round(r.Left, 3),
                            ["top"] = Math.Round(r.Top, 3),
                            ["width"] = Math.Round(r.Width, 3),
                            ["height"] = Math.Round(r.Height, 3),
                        })
                        .ToArray(),
                    ["unionLeft"] = Math.Round(Detail.UnionLeft, 3),
                    ["unionTop"] = Math.Round(Detail.UnionTop, 3),
                    ["unionWidth"] = Math.Round(Detail.UnionWidth, 3),
                    ["unionHeight"] = Math.Round(Detail.UnionHeight, 3),
                    ["fontSizePoints"] = Detail.FontSizePoints,
                    ["lineCount"] = Detail.LineCount,
                    ["lineCountSource"] = Detail.LineCountSource,
                    ["elementHeight"] = Detail.ElementHeight,
                },
        };
    }

    private static IntPtr FindWindowByTitle(string fragment)
    {
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    if (process.MainWindowHandle != IntPtr.Zero
                        && process.MainWindowTitle.Contains(fragment, StringComparison.OrdinalIgnoreCase))
                    {
                        return process.MainWindowHandle;
                    }
                }
                catch (InvalidOperationException)
                {
                    // The process exited between enumeration and the read.
                }
            }
        }

        return IntPtr.Zero;
    }

    private static string? ResolveSprite(string explicitPath)
    {
        if (!string.IsNullOrEmpty(explicitPath))
        {
            return Path.GetFullPath(explicitPath);
        }

        // The ZWJ family picture from this task's shaping evidence: a real
        // sprite, not the spike's gradient placeholder.
        var candidate = Path.Combine(FindRepoRoot(), "artifacts", "audits", "task-0.2B-2", "zwj", "zwj-family.png");
        return File.Exists(candidate) ? candidate : null;
    }

    /// <summary>
    /// The sprite file's own pixel dimensions, read from the encoded header.
    /// </summary>
    /// <remarks>
    /// Uses the codec rather than a decoded image because the plan has to exist
    /// before any drawing, and decoding a full sprite to learn its size would be
    /// work the overlay immediately repeats. Falls back to the same 64x64 the
    /// oval placeholder is drawn into when there is no usable file, so the plan
    /// is always complete.
    /// </remarks>
    private static (int Width, int Height) ReadSpriteNaturalSize(string? path)
    {
        const int PlaceholderSize = 64;

        if (string.IsNullOrEmpty(path) || !File.Exists(path))
        {
            return (PlaceholderSize, PlaceholderSize);
        }

        using var codec = SKCodec.Create(path);
        if (codec is null || codec.Info.Width <= 0 || codec.Info.Height <= 0)
        {
            return (PlaceholderSize, PlaceholderSize);
        }

        return (codec.Info.Width, codec.Info.Height);
    }

    private static string FindRepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);

        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "ClipSprite.sln")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        return Directory.GetCurrentDirectory();
    }
}
