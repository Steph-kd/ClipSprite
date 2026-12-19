using System.IO;
using SkiaSharp;

namespace ClipSprite.Spikes.M0.Visual.Overlay;

/// <summary>
/// Draws the sample feedback the task book asks the two routes to present:
/// a three-stroke rounded-rect halo plus a circular sprite placeholder.
/// </summary>
/// <remarks>
/// <para>
/// Both routes render through this same function so the measured difference is
/// the presentation path, not the pixels.
/// </para>
/// <para>
/// The surface is <c>Bgra8888</c> with <see cref="SKAlphaType.Premul"/>. That
/// layout is exactly what <c>UpdateLayeredWindow</c> with <c>AC_SRC_ALPHA</c>
/// expects, and getting it wrong is the classic cause of dark fringes on
/// semi-transparent edges - so the spike checks the premultiplied invariant
/// (<c>channel &lt;= alpha</c>) on the produced bitmap and reports it.
/// </para>
/// </remarks>
internal static class OverlayPainter
{
    /// <summary>Number of halo strokes, per PROJECT_PLAN 5.6 (3-4).</summary>
    internal const int HaloStrokeCount = 3;

    internal static readonly SKColor Accent = new(0x3B, 0x82, 0xF6);

    /// <summary>Allocates the offscreen surface the given size, premultiplied BGRA.</summary>
    internal static SKBitmap CreateSurface(int width, int height) =>
        new(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));

    /// <summary>
    /// Renders one frame into <paramref name="bitmap"/>.
    /// </summary>
    /// <param name="bitmap">Target surface, already sized by the caller.</param>
    /// <param name="targetWidth">Width of the feedback rectangle (the thing being annotated).</param>
    /// <param name="targetHeight">Height of the feedback rectangle.</param>
    /// <param name="phase">Animation phase in turns; rotates the sprite highlight.</param>
    /// <remarks>
    /// No <c>BlurEffect</c> is used anywhere: PROJECT_PLAN 5.6 asks for stacked
    /// strokes instead, and a blur would make the "halo is a gradient of
    /// distinct alphas" check meaningless.
    /// </remarks>
    internal static void Render(SKBitmap bitmap, int targetWidth, int targetHeight, double phase, SKImage? sprite = null)
    {
        ArgumentNullException.ThrowIfNull(bitmap);

        var width = bitmap.Width;
        var height = bitmap.Height;
        var inflateX = (width - targetWidth) / 2;
        var inflateY = (height - targetHeight) / 2;

        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);

        // Three concentric rounded-rect strokes: widest and faintest outermost,
        // narrowing and strengthening inwards. Over a constant backdrop this
        // composites to three distinct luminance plateaus, which is the
        // measurable form of "the halo is a gradient".
        for (var i = 0; i < HaloStrokeCount; i++)
        {
            var inset = i * 5;
            using var stroke = new SKPaint
            {
                IsAntialias = true,
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 8 - (i * 2),
                Color = Accent.WithAlpha((byte)(0x40 + (i * 0x40))),
            };

            var rect = new SKRect(
                inflateX + inset,
                inflateY + inset,
                inflateX + targetWidth - inset,
                inflateY + targetHeight - inset);

            canvas.DrawRoundRect(rect, 18, 18, stroke);
        }

        // Circular sprite placeholder. Its bounding-box corners stay fully
        // transparent, which is how "the sprite is round with transparent
        // edges" is verified without a human looking at it.
        var cx = width / 2f;
        var cy = height / 2f;
        var radius = (Math.Min(targetWidth, targetHeight) / 2f) - 40f;

        if (sprite is not null)
        {
            // The demo path: present a sprite that was actually decoded, so the
            // screenshot proves the decode-to-screen route rather than the
            // painter's own placeholder.
            var box = new SKRect(cx - radius, cy - radius, cx + radius, cy + radius);
            using var sampling = new SKPaint { IsAntialias = true };
            canvas.DrawImage(sprite, box, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), sampling);
        }
        else
        {
            var centre = new SKPoint(cx - (radius * 0.3f), cy - (radius * 0.3f));
            using var shader = SKShader.CreateRadialGradient(
                centre,
                radius * 1.4f,
                [SKColors.White, Accent],
                null,
                SKShaderTileMode.Clamp);
            using var fill = new SKPaint
            {
                IsAntialias = true,
                Style = SKPaintStyle.Fill,
                Shader = shader,
            };
            canvas.DrawCircle(cx, cy, radius, fill);
        }

        // A highlight arc that moves with the phase, so a "frame" is visibly a
        // new frame rather than the same bitmap re-presented.
        using (var highlight = new SKPaint
        {
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 6,
            StrokeCap = SKStrokeCap.Round,
            Color = SKColors.White.WithAlpha(0x99),
        })
        {
            var arcRect = new SKRect(
                cx - radius + 8,
                cy - radius + 8,
                cx + radius - 8,
                cy + radius - 8);

            canvas.DrawArc(arcRect, (float)((phase * 360.0) % 360.0), 90, false, highlight);
        }

        canvas.Flush();
    }

    /// <summary>Renders a standalone frame into a fresh bitmap.</summary>
    internal static SKBitmap RenderFrame(int width, int height, int targetWidth, int targetHeight, double phase)
    {
        var bitmap = CreateSurface(width, height);
        Render(bitmap, targetWidth, targetHeight, phase);
        return bitmap;
    }

    /// <summary>
    /// Counts pixels where a colour channel exceeds alpha. In a correctly
    /// premultiplied bitmap that count is zero; a non-zero count is the
    /// numeric signature of the dark-fringe bug.
    /// </summary>
    internal static int CountPremultipliedViolations(SKBitmap bitmap)
    {
        ArgumentNullException.ThrowIfNull(bitmap);

        var pixels = bitmap.GetPixelSpan();
        var violations = 0;

        for (var i = 0; i + 3 < pixels.Length; i += 4)
        {
            // Bgra8888 in memory: blue, green, red, alpha.
            var b = pixels[i];
            var g = pixels[i + 1];
            var r = pixels[i + 2];
            var a = pixels[i + 3];

            if (b > a || g > a || r > a)
            {
                violations++;
            }
        }

        return violations;
    }

    /// <summary>Alpha at a single pixel, for the "corners are fully transparent" check.</summary>
    internal static byte AlphaAt(SKBitmap bitmap, int x, int y)
    {
        ArgumentNullException.ThrowIfNull(bitmap);

        var pixels = bitmap.GetPixelSpan();
        var offset = (y * bitmap.RowBytes) + (x * 4) + 3;
        return offset >= 0 && offset < pixels.Length ? pixels[offset] : (byte)0;
    }

    /// <summary>Saves a bitmap as a PNG next to the other evidence.</summary>
    internal static void SavePng(SKBitmap bitmap, string path)
    {
        ArgumentNullException.ThrowIfNull(bitmap);

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        using var stream = File.Create(path);
        data.SaveTo(stream);
    }
}
