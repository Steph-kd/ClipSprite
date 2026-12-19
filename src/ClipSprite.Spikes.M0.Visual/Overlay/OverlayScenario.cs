using System.IO;
using System.Text.Json;
using ClipSprite.Platform.Windows.Overlay;
using ClipSprite.Spikes.M0.Visual.Cli;

namespace ClipSprite.Spikes.M0.Visual.Overlay;

/// <summary>
/// The <c>overlay</c> subcommand: measures one transparency route.
/// </summary>
/// <remarks>
/// Runs on the STA thread that <c>Main</c> is entered on; both routes need an
/// STA thread that owns their window.
/// </remarks>
internal static class OverlayScenario
{
    internal const int TargetWidth = 320;
    internal const int TargetHeight = 200;
    internal const int DefaultHaloInflatePx = 24;

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    internal static int Run(CommandLineOptions options)
    {
        var route = options.Get("route", "a").ToLowerInvariant();
        if (route is not ("a" or "b"))
        {
            Console.Error.WriteLine($"overlay: unknown route '{route}'; expected 'a' or 'b'.");
            return 2;
        }

        var seconds = options.GetInt("seconds", 3);
        var samples = options.GetInt("samples", 20);
        var outDir = options.Get("out", Path.Combine("artifacts", "audits", "task-0.2B-1", "overlay", $"route-{route}"));
        Directory.CreateDirectory(outDir);

        // A locked session silently produces worthless evidence: the lock
        // surface is what gets captured, DWM throttles composition, and every
        // reading still looks like a number. Refuse rather than write metrics
        // that cannot be told apart from real ones.
        var lockState = OverlayProbe.DetectLockState();
        if (lockState is not null)
        {
            Console.Error.WriteLine($"overlay: refusing to measure - {lockState}");
            Console.Error.WriteLine("overlay: unlock the session and re-run; a locked desktop cannot show or capture this window.");
            return 3;
        }

        var target = OverlayRunConfig.TargetOnPrimaryMonitor(TargetWidth, TargetHeight);
        var placed = OverlayGeometry.Place(target.Left, target.Top, target.Width, target.Height, DefaultHaloInflatePx);

        var config = new OverlayRunConfig(
            route,
            seconds,
            outDir,
            samples,
            TargetWidth,
            TargetHeight,
            DefaultHaloInflatePx,
            ClickProbe: !options.Has("no-click-probe"),
            FocusCheck: true);

        Console.WriteLine($"overlay: route {route}, target {target}, placed {placed}, {samples} samples, {seconds}s frame-rate window");

        using var backdrop = new BackdropWindow(placed);

        var metrics = route == "a"
            ? RouteAOverlayWindow.Run(config, backdrop)
            : RouteBOverlayWindow.Run(config, backdrop);

        var jsonPath = Path.Combine(outDir, "metrics.json");
        File.WriteAllText(jsonPath, JsonSerializer.Serialize(metrics, JsonOptions));

        Console.WriteLine($"overlay route {route}: firstFrame p50={metrics["firstFrameP50Ms"]}ms " +
            $"p95={metrics["firstFrameP95Ms"]}ms max={metrics["firstFrameMaxMs"]}ms " +
            $"fps={metrics["fps"]} dpi={metrics["dpi"]} " +
            $"workingSet={metrics["workingSetMbAfterRender"]}MB");
        Console.WriteLine($"overlay route {route}: metrics -> {jsonPath}");

        return 0;
    }
}
