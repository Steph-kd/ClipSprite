using ClipSprite.Core.Colors;

namespace ClipSprite.Sprites.Render;

/// <summary>One colour stop of the halo band.</summary>
/// <param name="Argb">Colour in <c>0xAARRGGBB</c>.</param>
/// <param name="Offset">Position across the band: 0 at the content edge, 1 at the outer edge.</param>
public readonly record struct HaloGradientStop(uint Argb, float Offset);

/// <summary>Where the second halo colour comes from.</summary>
public enum HaloGradientMode
{
    /// <summary>Derive it from the base colour (the default).</summary>
    Auto = 0,

    /// <summary>Use the colour the user picked.</summary>
    Manual = 1,
}

/// <summary>
/// Builds the two-to-four stop ramp the soft and inner halos are painted with.
/// </summary>
/// <remarks>
/// The data structure accepts up to four stops even though the settings UI only
/// exposes two; three or more stops are indistinguishable across an 8-24 px
/// band, and widening the UI later must not change this contract.
/// </remarks>
public static class HaloGradient
{
    /// <summary>How much the derived second colour raises value.</summary>
    public const double DerivedValueDelta = 0.18;

    /// <summary>How much the derived second colour lowers saturation.</summary>
    public const double DerivedSaturationDelta = 0.10;

    /// <summary>Derives the automatic second colour: brighter and less saturated.</summary>
    /// <param name="baseArgb">The chosen halo colour.</param>
    /// <returns>A colour with V + 18% and S - 10%, both clamped, alpha preserved.</returns>
    public static uint DeriveSecond(uint baseArgb)
    {
        var hsv = HsvColor.FromArgb(baseArgb);
        var value = Math.Clamp(hsv.V + DerivedValueDelta, 0.0, 1.0);
        var saturation = Math.Clamp(hsv.S - DerivedSaturationDelta, 0.0, 1.0);
        var rgb = HsvColor.ToArgb(hsv.H, saturation, value);

        return (baseArgb & 0xFF000000u) | (rgb & 0x00FFFFFFu);
    }

    /// <summary>Builds the colour ramp across the halo band.</summary>
    /// <param name="baseArgb">The halo colour from the settings.</param>
    /// <param name="mode">Auto derives the second colour; manual uses <paramref name="secondArgb"/>.</param>
    /// <param name="secondArgb">Second colour for <see cref="HaloGradientMode.Manual"/>; ignored in auto.</param>
    /// <param name="outerLight">True puts the brighter end at the outer edge of the band.</param>
    /// <returns>At least two stops with strictly increasing offsets in [0, 1].</returns>
    public static IReadOnlyList<HaloGradientStop> Build(
        uint baseArgb,
        HaloGradientMode mode,
        uint secondArgb,
        bool outerLight)
    {
        var second = mode == HaloGradientMode.Auto
            ? DeriveSecond(baseArgb)
            : (baseArgb & 0xFF000000u) | (secondArgb & 0x00FFFFFFu);

        // Both ends keep the base alpha: the halo's transparency lives in the
        // colour's alpha channel, and a second colour must not change the
        // overall opacity the user set.
        var first = baseArgb;
        var third = second;
        var middle = Blend(first, third, 0.5);

        return outerLight
            ? [new HaloGradientStop(first, 0f), new HaloGradientStop(middle, 0.5f), new HaloGradientStop(third, 1f)]
            : [new HaloGradientStop(third, 0f), new HaloGradientStop(middle, 0.5f), new HaloGradientStop(first, 1f)];
    }

    private static uint Blend(uint left, uint right, double weight)
    {
        byte Channel(int shift) => (byte)Math.Round(
            ((left >> shift) & 0xFF) * (1.0 - weight) + ((right >> shift) & 0xFF) * weight,
            MidpointRounding.AwayFromZero);

        return ((uint)Channel(24) << 24)
            | ((uint)Channel(16) << 16)
            | ((uint)Channel(8) << 8)
            | Channel(0);
    }
}
