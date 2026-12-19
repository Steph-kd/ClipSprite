using SkiaSharp;

namespace ClipSprite.Spikes.M0.Visual.Emoji;

/// <summary>The colour verdict for one rendered glyph.</summary>
/// <param name="NonTransparentPixels">Pixels with a non-zero alpha channel.</param>
/// <param name="SaturatedPixels">Pixels whose HSV saturation exceeds the threshold.</param>
/// <param name="HueBins">Counts per 60-degree hue bin, red at 0 degrees.</param>
/// <param name="SignificantBins">Bins holding at least one percent of the saturated pixels.</param>
/// <param name="DominantHueDegrees">Centre of the most populated bin.</param>
/// <param name="IsColour">True when at least two bins hold at least one saturated pixel.</param>
/// <param name="MeanSaturation">Mean saturation over the saturated pixels.</param>
internal sealed record EmojiColourResult(
    int NonTransparentPixels,
    int SaturatedPixels,
    int[] HueBins,
    int SignificantBins,
    int DominantHueDegrees,
    bool IsColour,
    double MeanSaturation);

/// <summary>
/// Decides whether a rendered glyph is actually coloured, from pixel statistics.
/// </summary>
/// <remarks>
/// <para>
/// Not by eye, and not by "does it look yellow in the screenshot": a monochrome
/// fallback drawn in white is indistinguishable from a colour emoji to anyone
/// glancing at a thumbnail, and the whole point of this spike is to find out
/// whether WPF's monochrome-only limitation has been escaped. The verdict here
/// is arithmetic over the bitmap.
/// </para>
/// <para>
/// Saturation is measured on the <b>un</b>premultiplied colour, because
/// premultiplying a coloured pixel towards its alpha flattens every channel
/// together and would report fully-transparent-looking greys for faint pixels.
/// </para>
/// </remarks>
internal static class HueAnalysis
{
    /// <summary>Number of 60-degree hue bins.</summary>
    public const int BinCount = 6;

    /// <summary>HSV saturation above which a pixel counts as coloured.</summary>
    public const double SaturationThreshold = 0.2;

    /// <summary>A bin needs at least this share of saturated pixels to count as significant.</summary>
    public const double SignificantShare = 0.01;

    /// <summary>Measures <paramref name="bitmap"/>.</summary>
    public static EmojiColourResult Analyze(SKBitmap bitmap)
    {
        var bins = new int[BinCount];
        var nonTransparent = 0;
        var saturated = 0;
        var saturationSum = 0.0;

        for (var y = 0; y < bitmap.Height; y++)
        {
            for (var x = 0; x < bitmap.Width; x++)
            {
                var pixel = bitmap.GetPixel(x, y);
                if (pixel.Alpha == 0)
                {
                    continue;
                }

                nonTransparent++;

                // Unpremultiply, so saturation describes the colour the glyph
                // was drawn in rather than how much of it landed on this pixel.
                var scale = 255.0 / pixel.Alpha;
                var r = Math.Min(255.0, pixel.Red * scale);
                var g = Math.Min(255.0, pixel.Green * scale);
                var b = Math.Min(255.0, pixel.Blue * scale);

                var max = Math.Max(r, Math.Max(g, b));
                var min = Math.Min(r, Math.Min(g, b));
                if (max <= 0)
                {
                    continue;
                }

                var saturation = (max - min) / max;
                if (saturation <= SaturationThreshold)
                {
                    continue;
                }

                saturated++;
                saturationSum += saturation;
                bins[HueBin(Hue(r, g, b))]++;
            }
        }

        var significant = 0;
        var threshold = saturated * SignificantShare;
        var dominant = 0;
        for (var i = 0; i < BinCount; i++)
        {
            if (bins[i] > threshold)
            {
                significant++;
            }

            if (bins[i] > bins[dominant])
            {
                dominant = i;
            }
        }

        var usedBins = bins.Count(b => b > 0);

        return new EmojiColourResult(
            nonTransparent,
            saturated,
            bins,
            significant,
            (dominant * 60) + 30,
            usedBins >= 2,
            saturated > 0 ? saturationSum / saturated : 0);
    }

    /// <summary>Standard HSV hue in degrees, 0 &lt;= hue &lt; 360.</summary>
    internal static double Hue(double r, double g, double b)
    {
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var delta = max - min;
        if (delta <= 0)
        {
            return 0;
        }

        double hue;
        if (max == r)
        {
            hue = 60 * (((g - b) / delta) % 6);
        }
        else if (max == g)
        {
            hue = 60 * (((b - r) / delta) + 2);
        }
        else
        {
            hue = 60 * (((r - g) / delta) + 4);
        }

        return hue < 0 ? hue + 360 : hue;
    }

    /// <summary>Which of the six 60-degree bins a hue falls in.</summary>
    internal static int HueBin(double hue)
    {
        var bin = (int)(hue / 60.0);
        return bin is < 0 or >= BinCount ? 0 : bin;
    }
}
