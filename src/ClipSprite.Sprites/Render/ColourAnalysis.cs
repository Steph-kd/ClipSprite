using System.Runtime.InteropServices;
using SkiaSharp;

namespace ClipSprite.Sprites.Render;

/// <summary>What the hue histogram of a rendered sprite says about its colour.</summary>
/// <param name="InkPixels">Pixels with any alpha at all.</param>
/// <param name="SaturatedPixels">Ink pixels whose unpemultiplied HSV saturation exceeds the threshold.</param>
/// <param name="HueBins">Counts per 60-degree hue bin, red at 0 degrees.</param>
/// <param name="DominantHueDegrees">Centre of the most populated bin.</param>
/// <param name="MeanSaturation">Mean saturation over the saturated pixels.</param>
/// <param name="IsColour">
/// True when at least <see cref="ColourAnalysis.ColourBinThreshold"/> hue bins
/// hold ink. This is the verdict the evidence quotes; it is derived from the
/// pixels, never assumed from the fact that a colour font was requested.
/// </param>
public sealed record SpriteColourStats(
    int InkPixels,
    int SaturatedPixels,
    int[] HueBins,
    int DominantHueDegrees,
    double MeanSaturation,
    bool IsColour);

/// <summary>
/// Decides whether a rendered sprite is actually in colour.
/// </summary>
/// <remarks>
/// <para>
/// The test is a hue histogram, not a look at the picture. Saturation is
/// measured on the <b>un</b>premultiplied colour, which is the colour the user
/// actually sees. Premultiplication scales all three channels by the same alpha,
/// so it happens to leave hue and saturation unchanged and the histogram would
/// agree either way — measuring on the straight colour is simply the honest
/// definition, and it stays right if this is ever handed a buffer with straight
/// alpha by mistake.
/// </para>
/// <para>
/// Greyscale ink lands in no bin at all — white, black and grey have zero
/// saturation — so a monochrome Emoji renders as "no saturated pixels" and is
/// reported as such rather than being flattered by a single stray hue.
/// </para>
/// </remarks>
public static class ColourAnalysis
{
    /// <summary>Number of 60-degree hue bins.</summary>
    public const int HueBinCount = 6;

    /// <summary>Minimum HSV saturation for a pixel to count as coloured.</summary>
    public const double SaturationThreshold = 0.2;

    /// <summary>How many non-empty bins make the sprite "in colour".</summary>
    public const int ColourBinThreshold = 2;

    /// <summary>Analyses a premultiplied BGRA buffer.</summary>
    public static SpriteColourStats Analyze(ReadOnlySpan<byte> bgraPremultiplied, int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(width);
        ArgumentOutOfRangeException.ThrowIfNegative(height);

        if (bgraPremultiplied.Length < (long)width * height * 4)
        {
            throw new ArgumentException(
                "the buffer is smaller than the declared geometry",
                nameof(bgraPremultiplied));
        }

        var bins = new int[HueBinCount];
        var inkPixels = 0;
        var saturatedPixels = 0;
        var saturationSum = 0.0;

        for (var pixel = 0; pixel < width * height; pixel++)
        {
            var at = pixel * 4;
            var alpha = bgraPremultiplied[at + 3];

            if (alpha == 0)
            {
                continue;
            }

            inkPixels++;

            // Un-premultiply; alpha is non-zero here.
            var blue = bgraPremultiplied[at] * 255.0 / alpha;
            var green = bgraPremultiplied[at + 1] * 255.0 / alpha;
            var red = bgraPremultiplied[at + 2] * 255.0 / alpha;

            var max = Math.Max(red, Math.Max(green, blue));
            var min = Math.Min(red, Math.Min(green, blue));

            if (max <= 0)
            {
                continue;
            }

            var saturation = (max - min) / max;
            if (saturation <= SaturationThreshold)
            {
                continue;
            }

            saturatedPixels++;
            saturationSum += saturation;
            bins[HueBin(red, green, blue, max, min)]++;
        }

        var dominantBin = 0;
        for (var index = 1; index < bins.Length; index++)
        {
            if (bins[index] > bins[dominantBin])
            {
                dominantBin = index;
            }
        }

        var populatedBins = bins.Count(count => count > 0);
        var meanSaturation = saturatedPixels == 0 ? 0.0 : saturationSum / saturatedPixels;

        return new SpriteColourStats(
            inkPixels,
            saturatedPixels,
            bins,
            (dominantBin * 60) + 30,
            Math.Round(meanSaturation, 6),
            populatedBins >= ColourBinThreshold);
    }

    /// <summary>Analyses a bitmap, normalising its layout to premultiplied BGRA first.</summary>
    public static SpriteColourStats Analyze(SKBitmap bitmap)
    {
        ArgumentNullException.ThrowIfNull(bitmap);

        var info = new SKImageInfo(bitmap.Width, bitmap.Height, SKColorType.Bgra8888, SKAlphaType.Premul);

        // Copied out through a normalised bitmap rather than read in place: a
        // bitmap handed in with another colour type or with straight alpha would
        // otherwise be analysed as if it were premultiplied BGRA.
        using var normalised = new SKBitmap(info);
        using (var canvas = new SKCanvas(normalised))
        using (var paint = new SKPaint { IsAntialias = false })
        {
            canvas.Clear(SKColors.Transparent);
            canvas.DrawBitmap(
                bitmap,
                new SKRect(0, 0, bitmap.Width, bitmap.Height),
                new SKSamplingOptions(SKFilterMode.Nearest),
                paint);
            canvas.Flush();
        }

        var bytes = new byte[info.BytesSize];
        Marshal.Copy(normalised.GetPixels(), bytes, 0, bytes.Length);

        return Analyze(bytes, bitmap.Width, bitmap.Height);
    }

    private static int HueBin(double red, double green, double blue, double max, double min)
    {
        var delta = max - min;
        double hue;

        if (delta <= 0)
        {
            hue = 0;
        }
        else if (max == red)
        {
            hue = 60 * (((green - blue) / delta) % 6);
        }
        else if (max == green)
        {
            hue = 60 * (((blue - red) / delta) + 2);
        }
        else
        {
            hue = 60 * (((red - green) / delta) + 4);
        }

        if (hue < 0)
        {
            hue += 360;
        }

        return Math.Clamp((int)(hue / 60), 0, HueBinCount - 1);
    }
}
