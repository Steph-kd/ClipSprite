using System.IO;
using SkiaSharp;

namespace ClipSprite.Spikes.M0.Visual.Emoji;

/// <summary>How a glyph run was pushed onto the canvas, in order of attempt.</summary>
internal enum EmojiRenderMode
{
    /// <summary><c>SKCanvas.DrawText</c> with an <see cref="SKFont"/>.</summary>
    FontDrawText = 0,

    /// <summary><c>SKCanvas.DrawText</c> with an <see cref="SKTextBlob"/>.</summary>
    TextBlob = 1,

    /// <summary>As <see cref="TextBlob"/> but with subpixel text edging.</summary>
    TextBlobSubpixel = 2,
}

/// <summary>Draws a string with a chosen typeface onto a transparent bitmap.</summary>
internal static class EmojiRenderer
{
    /// <summary>Padding added around the ink box so the edges are never clipped.</summary>
    private const int Padding = 8;

    /// <summary>Renders <paramref name="text"/> at <paramref name="size"/> points.</summary>
    public static SKBitmap Render(string text, SKTypeface typeface, float size, EmojiRenderMode mode)
    {
        using var font = new SKFont(typeface, size)
        {
            Edging = mode == EmojiRenderMode.TextBlobSubpixel ? SKFontEdging.SubpixelAntialias : SKFontEdging.Antialias,
            Subpixel = mode == EmojiRenderMode.TextBlobSubpixel,
            Hinting = SKFontHinting.None,
        };

        font.MeasureText(text, out var metrics);
        var width = Math.Max(1, (int)Math.Ceiling(metrics.Width) + (Padding * 2));
        var height = Math.Max(1, (int)Math.Ceiling(metrics.Height) + (Padding * 2));

        var bitmap = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);

        // Opaque white: colour-glyph typefaces (COLR/CBDT) substitute their own
        // palette, and a monochrome fallback then still yields white ink, which
        // keeps "is this actually coloured?" a question about the font rather
        // than about the paint we happened to choose.
        using var paint = new SKPaint { Color = SKColors.White, IsAntialias = true };

        var x = Padding - metrics.Left;
        var y = Padding - metrics.Top;

        switch (mode)
        {
            case EmojiRenderMode.FontDrawText:
                canvas.DrawText(text, x, y, SKTextAlign.Left, font, paint);
                break;

            case EmojiRenderMode.TextBlob:
            case EmojiRenderMode.TextBlobSubpixel:
                using (var blob = SKTextBlob.Create(text, font))
                {
                    if (blob is null)
                    {
                        throw new InvalidOperationException($"SkiaSharp could not build a text blob for '{text}'.");
                    }

                    canvas.DrawText(blob, x, y, paint);
                }

                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unknown render mode.");
        }

        canvas.Flush();
        return bitmap;
    }

    /// <summary>Saves the bitmap as a PNG.</summary>
    public static void SavePng(SKBitmap bitmap, string path)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100)
            ?? throw new InvalidOperationException("SkiaSharp refused to encode the emoji PNG.");
        File.WriteAllBytes(path, data.ToArray());
    }
}
