using SkiaSharp;

namespace ClipSprite.Sprites.Render;

/// <summary>
/// Makes the small PNG a history row shows instead of the full image
/// (task book §5.5).
/// </summary>
/// <remarks>
/// The popup must never decode a multi-megapixel original on the UI thread, so
/// every image row gets a thumbnail of at most 96 px on its longest side.
/// Failure is not fatal: the row falls back to its type glyph, which is why
/// this returns null instead of throwing.
/// </remarks>
public static class ThumbnailFactory
{
    /// <summary>Longest side of the produced thumbnail, in pixels.</summary>
    public const int MaxSidePx = 96;

    /// <summary>Encodes a thumbnail sized to <see cref="MaxSidePx"/>, or null on any failure.</summary>
    public static byte[]? Create(ReadOnlySpan<byte> pngBytes) => Create(pngBytes, MaxSidePx);

    /// <summary>
    /// Encodes a thumbnail whose longest side is <paramref name="maxSidePx"/>,
    /// or null on any failure.
    /// </summary>
    public static byte[]? Create(ReadOnlySpan<byte> pngBytes, int maxSidePx)
    {
        if (pngBytes.IsEmpty)
        {
            return null;
        }

        try
        {
            using var data = SKData.CreateCopy(pngBytes.ToArray());
            using var source = SKBitmap.Decode(data);
            if (source is null || source.Width <= 0 || source.Height <= 0)
            {
                return null;
            }

            var side = Math.Clamp(maxSidePx, 1, MaxSidePx * 4);
            var scale = (float)side / Math.Max(source.Width, source.Height);
            var width = Math.Max(1, (int)MathF.Round(source.Width * scale));
            var height = Math.Max(1, (int)MathF.Round(source.Height * scale));

            var info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
            using var target = new SKBitmap(info);
            using (var canvas = new SKCanvas(target))
            {
                // Transparent, not white: a PNG with alpha must keep it.
                canvas.Clear(SKColors.Transparent);
                using var image = SKImage.FromBitmap(source);
                canvas.DrawImage(
                    image,
                    new SKRect(0, 0, width, height),
                    new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
            }

            using var scaled = SKImage.FromBitmap(target);
            using var encoded = scaled.Encode(SKEncodedImageFormat.Png, 100);
            return encoded is null || encoded.Size == 0 ? null : encoded.ToArray();
        }
        catch
        {
            // Any decoder failure means "no thumbnail", never "no item".
            return null;
        }
    }
}
