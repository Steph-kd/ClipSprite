namespace ClipSprite.Core.Colors;

/// <summary>
/// A colour in HSV space: hue in degrees, saturation and value as fractions.
/// </summary>
/// <param name="H">Hue in [0, 360).</param>
/// <param name="S">Saturation in [0, 1].</param>
/// <param name="V">Value in [0, 1].</param>
/// <remarks>
/// The colour wheel works in HSV, while the stored setting is ARGB. Converting
/// here keeps that arithmetic out of the window code and makes it testable.
/// </remarks>
public readonly record struct HsvColor(double H, double S, double V)
{
    /// <summary>Converts an ARGB value into HSV.</summary>
    /// <param name="argb">Colour to convert; alpha is ignored.</param>
    /// <returns>Hue in [0, 360), saturation and value in [0, 1].</returns>
    public static HsvColor FromArgb(uint argb)
    {
        var r = ((argb >> 16) & 0xFF) / 255.0;
        var g = ((argb >> 8) & 0xFF) / 255.0;
        var b = (argb & 0xFF) / 255.0;

        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var delta = max - min;

        double h;
        if (delta <= double.Epsilon)
        {
            // Achromatic: hue is undefined, so report zero rather than a NaN
            // that would leak into the wheel's angle arithmetic.
            h = 0;
        }
        else if (max == r)
        {
            h = 60 * (((g - b) / delta) % 6);
        }
        else if (max == g)
        {
            h = 60 * (((b - r) / delta) + 2);
        }
        else
        {
            h = 60 * (((r - g) / delta) + 4);
        }

        if (h < 0)
        {
            h += 360;
        }

        if (h >= 360)
        {
            h -= 360;
        }

        var s = max <= double.Epsilon ? 0 : delta / max;
        return new HsvColor(h, s, max);
    }

    /// <summary>Converts HSV back into an opaque ARGB value.</summary>
    /// <param name="h">Hue in degrees; values outside [0, 360) are wrapped.</param>
    /// <param name="s">Saturation; clamped to [0, 1].</param>
    /// <param name="v">Value; clamped to [0, 1].</param>
    /// <returns>An ARGB value with alpha 0xFF.</returns>
    public static uint ToArgb(double h, double s, double v)
    {
        if (double.IsNaN(h) || double.IsInfinity(h))
        {
            h = 0;
        }

        s = double.IsNaN(s) ? 0 : Math.Clamp(s, 0, 1);
        v = double.IsNaN(v) ? 0 : Math.Clamp(v, 0, 1);

        h %= 360;
        if (h < 0)
        {
            h += 360;
        }

        var c = v * s;
        var x = c * (1 - Math.Abs(((h / 60) % 2) - 1));
        var m = v - c;

        var (r, g, b) = h switch
        {
            < 60 => (c, x, 0.0),
            < 120 => (x, c, 0.0),
            < 180 => (0.0, c, x),
            < 240 => (0.0, x, c),
            < 300 => (x, 0.0, c),
            _ => (c, 0.0, x),
        };

        var red = (uint)Math.Round((r + m) * 255);
        var green = (uint)Math.Round((g + m) * 255);
        var blue = (uint)Math.Round((b + m) * 255);

        return 0xFF000000u | (red << 16) | (green << 8) | blue;
    }
}
