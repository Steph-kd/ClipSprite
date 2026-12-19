using SkiaSharp;

namespace ClipSprite.Spikes.M0.Visual.Emoji;

/// <summary>One shaped-and-rasterised string.</summary>
/// <param name="Bitmap">Premultiplied BGRA bitmap, trimmed to the ink box.</param>
/// <param name="Shape">What DirectWrite's shaping pass produced.</param>
/// <param name="Colour">Hue/saturation statistics over the ink pixels.</param>
internal sealed record ShapedEmojiImage(
    SKBitmap Bitmap,
    ShapedRun Shape,
    EmojiColourResult Colour) : IDisposable
{
    /// <summary>Releases the bitmap; the run and the statistics are plain values.</summary>
    public void Dispose() => Bitmap.Dispose();
}

/// <summary>
/// Shapes with DirectWrite, rasterises with SkiaSharp, and reports what came out.
/// </summary>
/// <remarks>
/// <para>
/// The split is deliberate. Shaping is the part SkiaSharp cannot do and the part
/// Task 0.2B-1 measured as broken: DirectWrite runs the font's GSUB lookups and
/// answers with a glyph run. Rasterisation is the part SkiaSharp already does
/// well for this font - 0.2B-1 proved single-code-point emoji come out coloured -
/// so the same rasteriser is reused on the <b>shaped glyph indices</b>.
/// </para>
/// <para>
/// Drawing the original string with Skia would re-run its unshaped code-point
/// mapping and undo the result, so the shaped indices are the only input to the
/// canvas: this class never passes the text to Skia.
/// </para>
/// </remarks>
internal static class DirectWriteEmojiRenderer
{
    /// <summary>Padding around the drawing area, in pixels, to be trimmed off later.</summary>
    private const int Padding = 12;

    /// <summary>
    /// Shapes and rasterises <paramref name="text"/>.
    /// </summary>
    /// <param name="text">The string; joiners and variation selectors included.</param>
    /// <param name="emSizePx">Font size in pixels.</param>
    /// <param name="fontFamily">Family name to shape with and to rasterise from.</param>
    /// <param name="failureReason">Null on success, otherwise a stable token.</param>
    public static ShapedEmojiImage? Render(
        string text,
        float emSizePx,
        string fontFamily,
        out string? failureReason)
    {
        failureReason = null;

        if (!DirectWriteShaper.TryShape(text, emSizePx, fontFamily, out var shape, out failureReason))
        {
            return null;
        }

        var run = shape!;

        var typeface = SKTypeface.FromFamilyName(
            fontFamily,
            SKFontStyleWeight.Normal,
            SKFontStyleWidth.Normal,
            SKFontStyleSlant.Upright);

        if (typeface is null)
        {
            failureReason = "skia-typeface-missing:" + fontFamily;
            return null;
        }

        using (typeface)
        using (var font = new SKFont(typeface, emSizePx)
        {
            Edging = SKFontEdging.Antialias,
            Hinting = SKFontHinting.None,
            Subpixel = false,
        })
        {
            // The canvas is sized for the ink, not for the advances. A colour
            // glyph run can carry tight advances whose glyphs are wider than the
            // advance they sit on - the family sequence is exactly that case -
            // so the box is generous and the result is cropped to the pixels
            // that were actually drawn.
            var advanceSum = run.AdvancesDip.Length == 0 ? emSizePx : run.AdvancesDip.Sum();
            var drawnWidth = Math.Max(advanceSum, run.GlyphIndices.Length * (double)emSizePx);
            var width = Math.Max(1, (int)Math.Ceiling(drawnWidth) + (Padding * 2));
            var height = Math.Max(1, (int)Math.Ceiling(emSizePx * 2.2) + (Padding * 2));

            var bitmap = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
            using (var canvas = new SKCanvas(bitmap))
            {
                canvas.Clear(SKColors.Transparent);

                // DirectWrite's advances, not Skia's: the glyph run is drawn where
                // the shaper put it.
                var xPositions = new float[run.GlyphIndices.Length];
                var baseline = Padding + (float)(emSizePx * 1.15);
                var x = (float)Padding;
                for (var i = 0; i < xPositions.Length; i++)
                {
                    // Advance plus the run's own offset: a composed sequence puts
                    // its trailing glyphs in place with an offset and a zero
                    // advance, so the offset is part of the position.
                    var offset = i < run.AdvanceOffsetsDip.Length ? run.AdvanceOffsetsDip[i] : 0f;
                    xPositions[i] = x + offset;
                    x += i < run.AdvancesDip.Length ? run.AdvancesDip[i] : 0f;
                }

                // White paint: colour-glyph typefaces substitute their own palette,
                // and a monochrome fallback stays white, which is exactly how the
                // hue analysis tells the two apart.
                using var paint = new SKPaint { Color = SKColors.White, IsAntialias = true };

                // The builder takes glyph ids and explicit x positions, which is
                // precisely the shaped run; the string itself never reaches Skia.
                using var builder = new SKTextBlobBuilder();
                builder.AddHorizontalRun(run.GlyphIndices, font, xPositions, baseline);

                using var blob = builder.Build()
                    ?? throw new InvalidOperationException($"SkiaSharp could not build a glyph blob for '{text}'.");

                canvas.DrawText(blob, 0, 0, paint);
                canvas.Flush();
            }

            var cropped = CropToInk(bitmap);
            bitmap.Dispose();

            var colour = HueAnalysis.Analyze(cropped);
            return new ShapedEmojiImage(cropped, run, colour);
        }
    }

    /// <summary>
    /// Copies the non-transparent pixels into a bitmap of their own.
    /// </summary>
    /// <remarks>
    /// A sprite is placed by its content box (ADR-0004), so the sprite must not
    /// carry the padding the drawing pass needed. Cropping here also makes the
    /// ink measurements in the evidence identical to the PNG's dimensions.
    /// </remarks>
    private static SKBitmap CropToInk(SKBitmap source)
    {
        var left = source.Width;
        var top = source.Height;
        var right = -1;
        var bottom = -1;

        for (var y = 0; y < source.Height; y++)
        {
            for (var x = 0; x < source.Width; x++)
            {
                if (source.GetPixel(x, y).Alpha == 0)
                {
                    continue;
                }

                left = Math.Min(left, x);
                top = Math.Min(top, y);
                right = Math.Max(right, x);
                bottom = Math.Max(bottom, y);
            }
        }

        if (right < left)
        {
            var empty = new SKBitmap(1, 1, SKColorType.Bgra8888, SKAlphaType.Premul);
            using var emptyCanvas = new SKCanvas(empty);
            emptyCanvas.Clear(SKColors.Transparent);
            return empty;
        }

        var width = right - left + 1;
        var height = bottom - top + 1;
        var target = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);

        using (var canvas = new SKCanvas(target))
        using (var image = SKImage.FromBitmap(source))
        using (var paint = new SKPaint { IsAntialias = false })
        {
            canvas.Clear(SKColors.Transparent);
            canvas.DrawImage(
                image,
                new SKRect(left, top, right + 1, bottom + 1),
                new SKRect(0, 0, width, height),
                new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None),
                paint);
        }

        return target;
    }

    /// <summary>
    /// Copies the bitmap's pixels out as premultiplied BGRA, for a caller that
    /// wants a buffer rather than an <see cref="SKBitmap"/>.
    /// </summary>
    public static byte[] ToPremultipliedBgra(SKBitmap bitmap)
    {
        ArgumentNullException.ThrowIfNull(bitmap);

        var pixels = bitmap.GetPixelSpan();
        var buffer = new byte[bitmap.Width * bitmap.Height * 4];
        for (var y = 0; y < bitmap.Height; y++)
        {
            var sourceOffset = y * bitmap.RowBytes;
            var destinationOffset = y * bitmap.Width * 4;
            for (var x = 0; x < bitmap.Width * 4; x++)
            {
                buffer[destinationOffset + x] = pixels[sourceOffset + x];
            }
        }

        return buffer;
    }
}
