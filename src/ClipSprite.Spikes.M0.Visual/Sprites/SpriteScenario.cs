using System.Globalization;
using System.IO;
using ClipSprite.Spikes.M0.Visual.Cli;
using ClipSprite.Sprites;
using ClipSprite.Sprites.Tests;

namespace ClipSprite.Spikes.M0.Visual.Sprites;

/// <summary>Step 5 evidence: decode PNG / WebP / BMP / animated GIF and record what came back.</summary>
internal static class SpriteScenario
{
    public static int Run(CommandLineOptions options)
    {
        var outDir = options.Get("out", Path.Combine("artifacts", "audits", "task-0.2B-1", "sprites"));
        Directory.CreateDirectory(outDir);

        var fixtures = new (string Name, string FileName, byte[] Bytes)[]
        {
            ("png", "sample.png", TestAssets.CreatePng()),
            ("webp", "sample.webp", TestAssets.CreateWebp()),
            ("bmp", "sample.bmp", TestAssets.CreateBmp()),
            ("gif-animated", "sample-animated.gif", TestAssets.CreateAnimatedGif()),
        };

        var formats = new List<object>(fixtures.Length);
        var summary = new List<string>(fixtures.Length);
        DecodedSprite? animated = null;

        foreach (var (name, fileName, bytes) in fixtures)
        {
            var filePath = Path.Combine(outDir, fileName);
            File.WriteAllBytes(filePath, bytes);

            var sprite = SpriteDecoder.Decode(bytes);
            if (name == "gif-animated")
            {
                animated = sprite;
            }

            formats.Add(new
            {
                name,
                file = Path.GetFullPath(filePath),
                encodedBytes = bytes.Length,
                kind = sprite.Kind.ToString(),
                width = sprite.Width,
                height = sprite.Height,
                frameCount = sprite.Frames.Count,
                frameDurationsMs = sprite.Frames.Select(f => (int)f.Duration.TotalMilliseconds).ToArray(),
                repetitionCount = sprite.RepetitionCount,
                loopsForever = sprite.LoopsForever,
                contentHash = sprite.ContentHash,
                cornerAlpha = sprite.Frames[0].BgraPremultiplied[3],
                centreAlpha = AlphaAt(sprite.Frames[0], sprite.Width / 2, sprite.Height / 2),
                premultipliedViolations = CountPremultipliedViolations(sprite),
            });

            summary.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"  {name,-13} {sprite.Kind,-6} {sprite.Width}x{sprite.Height} frames={sprite.Frames.Count} " +
                $"durations=[{string.Join(",", sprite.Frames.Select(f => (int)f.Duration.TotalMilliseconds))}]ms " +
                $"repetition={sprite.RepetitionCount} hash={sprite.ContentHash[..16]}..."));
        }

        var rejections = new List<object>();
        AddRejection(rejections, "empty", () => SpriteDecoder.Decode(ReadOnlySpan<byte>.Empty));
        AddRejection(rejections, "not-an-image", () => SpriteDecoder.Decode("this is not an image"u8));
        AddRejection(rejections, "over-byte-limit", () =>
        {
            var png = TestAssets.CreatePng();
            return SpriteDecoder.Decode(png, maxBytes: png.Length - 1);
        });
        AddRejection(rejections, "over-side-limit", () => SpriteDecoder.Decode(TestAssets.CreatePng(), maxSidePx: 32));

        object? playback = null;
        if (animated is not null)
        {
            var player = new SpritePlayer(animated, () => 0);
            playback = new
            {
                cycleMs = player.CycleTicks / TimeSpan.TicksPerMillisecond,
                totalMs = player.LoopsForever ? (long?)null : player.TotalTicks / TimeSpan.TicksPerMillisecond,
                loopsForever = player.LoopsForever,
                segments = player.Segments.Select(s => new
                {
                    frameIndex = s.FrameIndex,
                    startMs = s.StartTicks / TimeSpan.TicksPerMillisecond,
                    endMs = s.EndTicks / TimeSpan.TicksPerMillisecond,
                }).ToArray(),
                samples = new long[] { 0, 50, 99, 100, 299, 300, 599, 600, 700 }.Select(ms => new
                {
                    elapsedMs = ms,
                    frameIndex = player.FrameIndexAt(ms * TimeSpan.TicksPerMillisecond),
                }).ToArray(),
            };
        }

        JsonOut.Write(Path.Combine(outDir, "decode.json"), new
        {
            generatedAt = DateTimeOffset.Now.ToString("O", CultureInfo.InvariantCulture),
            outDir = Path.GetFullPath(outDir),
            formats,
            playback,
            rejections,
        });

        foreach (var line in summary)
        {
            Console.WriteLine(line);
        }

        return 0;
    }

    private static void AddRejection(List<object> target, string name, Func<DecodedSprite> action)
    {
        try
        {
            action();
            target.Add(new { name, rejected = false, message = "NOT REJECTED" });
        }
        catch (SpriteDecodeException ex)
        {
            target.Add(new { name, rejected = true, exception = nameof(SpriteDecodeException), message = ex.Message });
        }
    }

    private static byte AlphaAt(SpriteFrame frame, int x, int y) => frame.BgraPremultiplied[(y * frame.Stride) + (x * 4) + 3];

    private static int CountPremultipliedViolations(DecodedSprite sprite)
    {
        var violations = 0;
        foreach (var frame in sprite.Frames)
        {
            for (var i = 0; i < frame.BgraPremultiplied.Length; i += 4)
            {
                var alpha = frame.BgraPremultiplied[i + 3];
                if (frame.BgraPremultiplied[i] > alpha ||
                    frame.BgraPremultiplied[i + 1] > alpha ||
                    frame.BgraPremultiplied[i + 2] > alpha)
                {
                    violations++;
                }
            }
        }

        return violations;
    }
}
