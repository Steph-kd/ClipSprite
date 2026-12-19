using ClipSprite.Core.Halo;
using SkiaSharp;

namespace ClipSprite.Sprites.Render;

/// <summary>
/// Paints a halo by evaluating <see cref="HaloProfile"/> at every pixel.
/// </summary>
/// <remarks>
/// <para>
/// The demo draws its halo with a per-pixel falloff measured from the edge of
/// the shape, so that is what this type does: a signed distance to the rounded
/// rectangle, then the style's own curve. A blurred fill would be one draw call
/// cheaper, but its blur radius and its shape at the corners are both free
/// parameters the demo does not have, and the screenshot check reads the alpha
/// of individual pixels rather than the overall glow.
/// </para>
/// <para>
/// Distances repeat heavily - a 600 px wide band has 600 pixels at the same
/// distance from an edge - so the curve is sampled into a small table first
/// (one entry per quarter pixel) and the fill only does a lookup.
/// </para>
/// </remarks>
internal static class HaloRaster
{
    /// <summary>Table entries per pixel of distance; four is far finer than 8-bit alpha.</summary>
    private const int TableSteps = 4;

    /// <summary>
    /// The outward halo of <paramref name="content"/>: the glow around it.
    /// Inside the outline nothing is painted (task M2-4K) - the selected text
    /// is left alone and only the air around it lights up.
    /// </summary>
    public static byte[] RenderOutward(
        int width,
        int height,
        SKRect content,
        HaloOptions halo,
        byte baseAlpha)
    {
        if (baseAlpha == 0 || content.Width < 1 || content.Height < 1)
        {
            return new byte[Math.Max(0, width * height * 4)];
        }

        var radius = Math.Min(
            (float)HaloProfile.CornerRadiusPx(wholeWindow: false),
            Math.Min(content.Width, content.Height) / 2f);

        var reach = Math.Max(1, HaloProfile.Pad(halo.SpreadPx, halo.ThicknessPx));
        var table = BuildTable(
            reach,
            distance => HaloProfile.Outward(
                halo.Style, distance, halo.SpreadPx, halo.ThicknessPx, halo.IntensityPercent));

        return Fill(
            width,
            height,
            halo.Argb,
            baseAlpha,
            halo.Style,
            (x, y) => table.Sample(Math.Max(0.0, SignedDistance(content, radius, x, y))));
    }

    /// <summary>
    /// The inward halo of <paramref name="content"/>: light coming in from the
    /// shape's own edge. Pixels outside stay clear, except the solid style's
    /// outer skirt, which is what makes a solid frame read as a frame.
    /// </summary>
    public static byte[] RenderInward(
        int width,
        int height,
        SKRect content,
        HaloOptions halo,
        byte baseAlpha)
    {
        if (baseAlpha == 0 || content.Width < 1 || content.Height < 1)
        {
            return new byte[Math.Max(0, width * height * 4)];
        }

        var radius = Math.Min(
            (float)HaloProfile.CornerRadiusPx(wholeWindow: true),
            Math.Min(content.Width, content.Height) / 2f);

        var reach = Math.Max(1, HaloProfile.Pad(halo.SpreadPx, halo.ThicknessPx));
        var table = BuildTable(
            reach,
            distance => HaloProfile.Inward(
                halo.Style, distance, halo.SpreadPx, halo.ThicknessPx, halo.IntensityPercent));

        // Only the solid style has a skirt outside the frame; soft and inner
        // stop exactly on it, which is what the demo does.
        var outer = halo.Style == HaloStyleKind.Solid
            ? BuildTable(6, distance => HaloProfile.SolidOuterSkirt(distance, halo.IntensityPercent))
            : BuildTable(0, _ => 0.0);

        return Fill(
            width,
            height,
            halo.Argb,
            baseAlpha,
            halo.Style,
            (x, y) =>
            {
                var distance = SignedDistance(content, radius, x, y);
                return distance >= 0 ? outer.Sample(distance) : table.Sample(-distance);
            });
    }

    /// <summary>
    /// One band per selected window edge. Each band is the inward curve measured
    /// from its own edge, faded out at both ends by
    /// <see cref="HaloBandFade"/>, and two bands meeting at a corner take the
    /// larger weight rather than the sum.
    /// </summary>
    public static byte[] RenderBands(
        int width,
        int height,
        IReadOnlyList<HaloBandRect> bands,
        HaloOptions halo,
        byte baseAlpha,
        int fadeLengthPx)
    {
        var buffer = new byte[Math.Max(0, width * height * 4)];
        if (baseAlpha == 0 || bands.Count == 0)
        {
            return buffer;
        }

        // Task M2-4J F-3: the table reaches exactly as far as the band is deep.
        var reach = HaloProfile.BandDepth(halo.ThicknessPx, halo.SpreadPx);
        var table = BuildTable(
            reach,
            distance => HaloProfile.Inward(
                halo.Style, distance, halo.SpreadPx, halo.ThicknessPx, halo.IntensityPercent));

        var fade = Math.Max(1, fadeLengthPx);
        var weights = new double[width * height];

        foreach (var band in bands)
        {
            var rect = band.Rect;
            if (rect.IsEmpty)
            {
                continue;
            }

            var left = Math.Max(0, rect.Left);
            var top = Math.Max(0, rect.Top);
            var right = Math.Min(width, rect.Right);
            var bottom = Math.Min(height, rect.Bottom);
            if (right <= left || bottom <= top)
            {
                continue;
            }

            for (var y = top; y < bottom; y++)
            {
                for (var x = left; x < right; x++)
                {
                    var (distance, along, start, end) = BandSample(rect, band.Edge, x, y);
                    var weight = table.Sample(distance) * HaloBandFade.Weight(along, start, end, fade);
                    if (weight <= 0)
                    {
                        continue;
                    }

                    var index = (y * width) + x;
                    if (weights[index] < weight)
                    {
                        weights[index] = weight;
                    }
                }
            }
        }

        var (red, green, blue) = Channels(halo.Argb);
        for (var index = 0; index < weights.Length; index++)
        {
            var weight = weights[index];
            if (weight <= 0)
            {
                continue;
            }

            var alpha = ToAlpha(baseAlpha, HaloProfile.Composite(halo.Style, weight));
            if (alpha == 0)
            {
                continue;
            }

            WritePremultiplied(buffer, index * 4, red, green, blue, alpha);
        }

        return buffer;
    }

    /// <summary>
    /// The signed distance from a pixel to a rounded rectangle: positive
    /// outside, negative inside, measured in pixels from the outline.
    /// </summary>
    public static double SignedDistance(SKRect rect, float radius, int x, int y)
    {
        var halfWidth = rect.Width / 2f;
        var halfHeight = rect.Height / 2f;
        var centreX = rect.Left + halfWidth;
        var centreY = rect.Top + halfHeight;

        // Pixel centres, so a one-pixel edge is symmetric about its own middle.
        var qx = Math.Abs(x + 0.5f - centreX) - halfWidth + radius;
        var qy = Math.Abs(y + 0.5f - centreY) - halfHeight + radius;

        var outside = Math.Sqrt((Math.Max(qx, 0) * Math.Max(qx, 0)) + (Math.Max(qy, 0) * Math.Max(qy, 0)));
        var inside = Math.Min(Math.Max(qx, qy), 0);

        return outside + inside - radius;
    }

    private static (double Distance, int Along, int Start, int End) BandSample(
        PixelRect rect,
        HaloEdgeMask edge,
        int x,
        int y) =>
        edge switch
        {
            HaloEdgeMask.Top => (y - rect.Top, x, rect.Left, rect.Right - 1),
            HaloEdgeMask.Bottom => (rect.Bottom - 1 - y, x, rect.Left, rect.Right - 1),
            HaloEdgeMask.Left => (x - rect.Left, y, rect.Top, rect.Bottom - 1),
            _ => (rect.Right - 1 - x, y, rect.Top, rect.Bottom - 1),
        };

    private static byte[] Fill(
        int width,
        int height,
        uint argb,
        byte baseAlpha,
        HaloStyleKind style,
        Func<int, int, double> factorAt)
    {
        var buffer = new byte[Math.Max(0, width * height * 4)];
        if (baseAlpha == 0 || width <= 0 || height <= 0)
        {
            return buffer;
        }

        var (red, green, blue) = Channels(argb);

        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var factor = factorAt(x, y);
                if (factor <= 0)
                {
                    continue;
                }

                var alpha = ToAlpha(baseAlpha, HaloProfile.Composite(style, factor));
                if (alpha == 0)
                {
                    continue;
                }

                WritePremultiplied(buffer, (((y * width) + x) * 4), red, green, blue, alpha);
            }
        }

        return buffer;
    }

    private static byte ToAlpha(byte baseAlpha, double factor) =>
        (byte)Math.Clamp(Math.Round(baseAlpha * factor, MidpointRounding.AwayFromZero), 0.0, 255.0);

    private static void WritePremultiplied(byte[] buffer, int offset, byte red, byte green, byte blue, byte alpha)
    {
        // Premultiplied, because that is what UpdateLayeredWindow expects; a
        // straight colour here would bloom at low alpha.
        buffer[offset] = (byte)((blue * alpha) / 255);
        buffer[offset + 1] = (byte)((green * alpha) / 255);
        buffer[offset + 2] = (byte)((red * alpha) / 255);
        buffer[offset + 3] = alpha;
    }

    private static (byte Red, byte Green, byte Blue) Channels(uint argb)
        => ((byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);

    /// <summary>
    /// Samples one curve into a table indexed by distance; anything past the
    /// table's reach reads as zero.
    /// </summary>
    private static FactorTable BuildTable(int reachPx, Func<double, double> curve)
    {
        var entries = ((reachPx + 1) * TableSteps) + 1;
        var values = new double[entries];

        for (var index = 0; index < entries; index++)
        {
            values[index] = curve(index / (double)TableSteps);
        }

        return new FactorTable(values, TableSteps);
    }

    private readonly struct FactorTable
    {
        private readonly double[] _values;
        private readonly int _steps;

        public FactorTable(double[] values, int steps)
        {
            _values = values;
            _steps = steps;
        }

        public double Sample(double distance)
        {
            if (!(distance >= 0) || distance >= (_values.Length - 1) / (double)_steps)
            {
                return 0.0;
            }

            var index = (int)Math.Round(distance * _steps, MidpointRounding.AwayFromZero);
            return _values[index];
        }
    }
}
