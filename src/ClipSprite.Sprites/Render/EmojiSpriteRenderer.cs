using System.Collections.Concurrent;
using SkiaSharp;

namespace ClipSprite.Sprites.Render;

/// <summary>
/// Draws a system Emoji glyph onto a transparent bitmap.
/// </summary>
/// <remarks>
/// <para>
/// The same route the M0 spike settled on: an <see cref="SKFont"/> over the
/// platform Emoji face, pushed with <c>SKCanvas.DrawText</c>. The spike tried
/// text blobs and subpixel edging as well and found no colour advantage, so the
/// simplest of the three is what the product uses.
/// </para>
/// <para>
/// The paint is opaque white on purpose. A colour-glyph face substitutes its own
/// palette, so the paint colour is irrelevant when the font is colourful; when
/// it is not, white ink makes "is this actually in colour?" a question about the
/// font rather than about the paint, which is what the evidence for this round
/// needs to report honestly.
/// </para>
/// </remarks>
public static class EmojiSpriteRenderer
{
    /// <summary>The Emoji face this build draws with.</summary>
    public const string FontFamily = "Segoe UI Emoji";

    /// <summary>Transparent margin kept around the ink box so edges are never clipped.</summary>
    public const int PaddingPx = 8;

    /// <summary>How many rendered glyphs are kept before the cache is dropped.</summary>
    public const int CacheLimit = 64;

    private static readonly ConcurrentDictionary<string, SKBitmap> Cache = new(StringComparer.Ordinal);

    /// <summary>
    /// The Emoji typeface, or the default face when the platform does not have
    /// one. Never null: a machine without the Emoji font still draws something,
    /// and the colour evidence will say it came out monochrome.
    /// </summary>
    public static SKTypeface ResolveTypeface() =>
        SKTypeface.FromFamilyName(FontFamily) ?? SKTypeface.Default;

    /// <summary>True when the Emoji face this build prefers is installed.</summary>
    public static bool HasEmojiFont() =>
        SKTypeface.FromFamilyName(FontFamily) is { } face && face.FamilyName.Contains("Emoji", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Renders <paramref name="glyph"/> at <paramref name="sizePx"/> points onto a
    /// transparent, premultiplied BGRA bitmap.
    /// </summary>
    /// <remarks>
    /// The returned bitmap's size follows the font's own metrics, so its height
    /// is only approximately <paramref name="sizePx"/>; the caller fits it to
    /// the wanted height. Results are cached because the settings page renders
    /// the same sixteen glyphs over and over, and a glyph outline is by far the
    /// most expensive part of a feedback frame.
    /// </remarks>
    public static SKBitmap Render(string glyph, float sizePx)
    {
        ArgumentException.ThrowIfNullOrEmpty(glyph);

        var size = Math.Clamp(sizePx, 1f, SpriteSizing.MaxSidePx);
        var key = glyph + "|" + size.ToString("R", System.Globalization.CultureInfo.InvariantCulture);

        if (Cache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        if (Cache.Count >= CacheLimit)
        {
            Cache.Clear();
        }

        var bitmap = Draw(glyph, size);
        Cache[key] = bitmap;
        return bitmap;
    }

    /// <summary>Drops every cached glyph. Used by tests that measure the cold path.</summary>
    public static void ClearCache() => Cache.Clear();

    private static SKBitmap Draw(string glyph, float size)
    {
        using var typeface = ResolveTypeface();
        using var font = new SKFont(typeface, size)
        {
            Edging = SKFontEdging.Antialias,
            Subpixel = false,
            Hinting = SKFontHinting.None,
        };

        font.MeasureText(glyph, out var metrics);

        var width = Math.Max(1, (int)Math.Ceiling(metrics.Width) + (PaddingPx * 2));
        var height = Math.Max(1, (int)Math.Ceiling(metrics.Height) + (PaddingPx * 2));

        var bitmap = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Transparent);
            using var paint = new SKPaint { Color = SKColors.White, IsAntialias = true };

            canvas.DrawText(
                glyph,
                PaddingPx - metrics.Left,
                PaddingPx - metrics.Top,
                SKTextAlign.Left,
                font,
                paint);

            canvas.Flush();
        }

        return bitmap;
    }
}
