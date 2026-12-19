using System.Diagnostics;
using System.Globalization;
using System.IO;
using ClipSprite.Core.Clipboard;
using ClipSprite.Core.History;
using ClipSprite.Platform.Windows.Overlay;
using ClipSprite.Spikes.M0.Visual.Cli;
using ClipSprite.Spikes.M0.Visual.Overlay;
using ClipSprite.Sprites;
using ClipSprite.Storage;
using SkiaSharp;

namespace ClipSprite.Spikes.M0.Visual.Demo;

/// <summary>
/// Step 8: the whole pipeline once, end to end.
/// </summary>
/// <remarks>
/// Sprite bytes are produced, decoded to premultiplied BGRA, stored behind a
/// full-text index, and then presented through route B's layered window - the
/// same stack the product will use, in one process, so a break between the
/// stages shows up here rather than three tasks later.
/// </remarks>
internal static class DemoScenario
{
    private const int SpriteSizePx = 160;
    private const double OverlaySeconds = 1.5;
    private const int OverlaySamples = 20;

    public static int Run(CommandLineOptions options)
    {
        var outDir = Path.GetFullPath(options.Get("out", Path.Combine("artifacts", "audits", "task-0.2B-1", "demo")));
        Directory.CreateDirectory(outDir);

        var timer = Stopwatch.StartNew();

        // --- 1. a sprite, generated rather than shipped -----------------------
        var spriteBytes = GenerateSpritePng(SpriteSizePx);
        var spriteSourcePath = Path.Combine(outDir, "sprite-source.png");
        File.WriteAllBytes(spriteSourcePath, spriteBytes);

        var decoded = SpriteDecoder.Decode(spriteBytes);
        var decodeMs = timer.Elapsed.TotalMilliseconds;

        Console.WriteLine(
            $"  decode         : {decoded.Kind} {decoded.Width}x{decoded.Height} frames={decoded.Frames.Count} " +
            $"hash={decoded.ContentHash[..16]}... in {decodeMs:0.0} ms");

        // --- 2. storage, under the task's own data directory ------------------
        var demoDataDir = Path.GetFullPath(Path.Combine("data", "spike", "0.2B-1", "demo"));
        var allowedRoot = Path.GetFullPath(Path.Combine("data", "spike", "0.2B-1")) + Path.DirectorySeparatorChar;

        Console.WriteLine($"  temp data dir  : {demoDataDir}");

        if (!demoDataDir.StartsWith(allowedRoot, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(demoDataDir, allowedRoot.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
        {
            Console.Error.WriteLine($"demo: refusing to use '{demoDataDir}', which is not a subdirectory of '{allowedRoot}'.");
            return 3;
        }

        Directory.CreateDirectory(demoDataDir);

        var blobRelativeDirectory = Path.Combine("data", "spike", "0.2B-1", "demo", "sprites", Guid.NewGuid().ToString("N"));
        var blobFullDirectory = Path.GetFullPath(blobRelativeDirectory);
        Directory.CreateDirectory(blobFullDirectory);
        var blobFullPath = Path.Combine(blobFullDirectory, "sprite.png");
        File.WriteAllBytes(blobFullPath, spriteBytes);

        var blobPathRelativeToRoot = Path.GetRelativePath(Environment.CurrentDirectory, blobFullPath);
        var databasePath = Path.Combine(demoDataDir, "history.db");

        long textItemId;
        long imageItemId;
        int searchHits;
        StorageDiagnostics diagnostics;

        using (var store = new HistoryStore(databasePath, new StorageOptions()))
        {
            var text = "从剪贴板复制的样本文本 clipboard demo text 你好世界";
            textItemId = store.Insert(ClipItem.New(
                ClipItemKind.Text,
                ClipboardFingerprint.Compute(ClipboardPayloadKind.Text, System.Text.Encoding.UTF8.GetBytes(text)),
                TextPreview.Truncate(text),
                System.Text.Encoding.UTF8.GetByteCount(text),
                null,
                DateTimeOffset.Now));

            imageItemId = store.Insert(ClipItem.New(
                ClipItemKind.Image,
                ClipboardFingerprint.Compute(ClipboardPayloadKind.Image, spriteBytes),
                string.Create(CultureInfo.InvariantCulture, $"sprite {decoded.Width}x{decoded.Height}"),
                spriteBytes.Length,
                blobPathRelativeToRoot,
                DateTimeOffset.Now));

            searchHits = store.Search("好世").Count;
            diagnostics = store.GetDiagnostics();
        }

        var storageMs = timer.Elapsed.TotalMilliseconds - decodeMs;

        Console.WriteLine(
            $"  storage        : text id {textItemId}, image id {imageItemId}, search 好世 -> {searchHits} hit(s), " +
            $"items {diagnostics.ItemCount}, fts {diagnostics.FtsRowCount}, db {diagnostics.DatabaseBytes} B in {storageMs:0.0} ms");

        // --- 3. present it through route B -----------------------------------
        var target = OverlayRunConfig.TargetOnPrimaryMonitor(OverlayScenario.TargetWidth, OverlayScenario.TargetHeight);
        var placed = OverlayGeometry.Place(
            target.Left,
            target.Top,
            target.Width,
            target.Height,
            OverlayScenario.DefaultHaloInflatePx);

        var config = new OverlayRunConfig(
            "b",
            OverlaySeconds,
            outDir,
            OverlaySamples,
            OverlayScenario.TargetWidth,
            OverlayScenario.TargetHeight,
            OverlayScenario.DefaultHaloInflatePx,
            ClickProbe: false,
            FocusCheck: true,
            SpritePath: spriteSourcePath);

        var overlayTimer = Stopwatch.StartNew();
        using (var backdrop = new BackdropWindow(placed))
        {
            var metrics = RouteBOverlayWindow.Run(config, backdrop);
            overlayTimer.Stop();

            var totalMs = timer.Elapsed.TotalMilliseconds;

            JsonOut.Write(Path.Combine(outDir, "demo.json"), new
            {
                generatedAt = DateTimeOffset.Now.ToString("O", CultureInfo.InvariantCulture),
                outDir = outDir,
                decode = new
                {
                    sourceBytes = spriteBytes.Length,
                    spriteSourcePath,
                    kind = decoded.Kind.ToString(),
                    width = decoded.Width,
                    height = decoded.Height,
                    frameCount = decoded.Frames.Count,
                    contentHash = decoded.ContentHash,
                    elapsedMs = Math.Round(decodeMs, 3),
                },
                storage = new
                {
                    databasePath,
                    textItemId,
                    imageItemId,
                    blobPath = blobPathRelativeToRoot,
                    blobBytes = spriteBytes.Length,
                    searchQuery = "好世",
                    searchHits,
                    itemCount = diagnostics.ItemCount,
                    ftsRowCount = diagnostics.FtsRowCount,
                },
                overlay = new
                {
                    route = "b",
                    seconds = OverlaySeconds,
                    samples = OverlaySamples,
                    firstFrameP50Ms = metrics.GetValueOrDefault("firstFrameP50Ms"),
                    firstFrameP95Ms = metrics.GetValueOrDefault("firstFrameP95Ms"),
                    firstFrameMaxMs = metrics.GetValueOrDefault("firstFrameMaxMs"),
                    screenshotPng = metrics.GetValueOrDefault("screenshotPng"),
                    spritePng = metrics.GetValueOrDefault("spritePng"),
                    spritePresented = metrics.GetValueOrDefault("spriteSource"),
                    foregroundPidUnchanged = metrics.GetValueOrDefault("foregroundPidUnchanged"),
                    overlayElapsedMs = Math.Round(overlayTimer.Elapsed.TotalMilliseconds, 3),
                },
                timing = new
                {
                    decodeMs = Math.Round(decodeMs, 3),
                    storageMs = Math.Round(storageMs, 3),
                    overlayMs = Math.Round(overlayTimer.Elapsed.TotalMilliseconds, 3),
                    totalMs = Math.Round(totalMs, 3),
                },
                cleanup = new
                {
                    demoDataDir,
                    deleted = true,
                    note = "only this subdirectory is removed; the database and blob live nowhere else",
                },
            });

            Console.WriteLine(
                $"  overlay        : p50 {metrics["firstFrameP50Ms"]} ms, p95 {metrics["firstFrameP95Ms"]} ms, " +
                $"screenshot {metrics["screenshotPng"]}");
            Console.WriteLine($"  total          : {totalMs:0.0} ms");
        }

        // --- 4. remove exactly the directory this run created ----------------
        if (Directory.Exists(demoDataDir))
        {
            Directory.Delete(demoDataDir, recursive: true);
        }

        Console.WriteLine($"  cleanup        : removed {demoDataDir} (exists afterwards: {Directory.Exists(demoDataDir)})");

        return 0;
    }

    /// <summary>A 160 px sprite with transparent corners and a coloured ring.</summary>
    private static byte[] GenerateSpritePng(int size)
    {
        using var bitmap = new SKBitmap(size, size, SKColorType.Bgra8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Transparent);

            var centre = size / 2f;
            using var shader = SKShader.CreateSweepGradient(
                new SKPoint(centre, centre),
                [new SKColor(0x3B, 0x82, 0xF6), new SKColor(0x22, 0xC5, 0x5E), new SKColor(0xF5, 0x9E, 0x0B), new SKColor(0x3B, 0x82, 0xF6)],
                null);

            using var body = new SKPaint { IsAntialias = true, Shader = shader };
            canvas.DrawCircle(centre, centre, centre - 10, body);

            using var hole = new SKPaint { IsAntialias = true, Color = SKColors.Transparent, BlendMode = SKBlendMode.Clear };
            canvas.DrawCircle(centre, centre, (centre - 10) * 0.45f, hole);

            using var ring = new SKPaint
            {
                IsAntialias = true,
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 4,
                Color = SKColors.White.WithAlpha(0xCC),
            };
            canvas.DrawCircle(centre, centre, centre - 10, ring);
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100)
            ?? throw new InvalidOperationException("SkiaSharp refused to encode the demo sprite.");
        return data.ToArray();
    }
}
