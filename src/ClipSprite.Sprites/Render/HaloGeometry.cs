using SkiaSharp;

namespace ClipSprite.Sprites.Render;

/// <summary>
/// Turns a content rectangle and halo settings into the rounded rectangle to
/// stroke.
/// </summary>
/// <remarks>
/// Pure geometry, no drawing: the stroke is centred on the outline, so the
/// visible halo extends half the thickness past the content on every side. That
/// is the number the Win32 overlay needs when it decides how much larger than
/// the selection its layered window has to be.
/// </remarks>
public static class HaloGeometry
{
    /// <summary>The halo thickness the product plan asks for, in pixels.</summary>
    public const int DefaultThicknessPx = 24;

    /// <summary>Corner radius used when the settings do not say.</summary>
    public const int DefaultCornerRadiusPx = 12;

    /// <summary>How far the stroke reaches past the content, in pixels.</summary>
    public static int InflationFor(int thicknessPx) => Math.Max(0, thicknessPx) / 2;

    /// <summary>
    /// Builds the stroked outline for <paramref name="contentRect"/>.
    /// </summary>
    /// <remarks>
    /// A negative thickness or radius reads as zero rather than throwing: both
    /// are user-editable settings, and a hand-edited file should degrade to "no
    /// halo decoration" instead of taking the feedback window down. A content
    /// rectangle with no area yields an empty outline at the same anchor.
    /// </remarks>
    public static SKRoundRect Build(SKRectI contentRect, HaloOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var inflation = InflationFor(options.ThicknessPx);

        // Tested on the content, before the halo widens it: inflating a
        // degenerate rectangle by 12px a side would give it a positive width and
        // quietly turn "nothing selected" into a 24px outline.
        if (contentRect.Width <= 0 || contentRect.Height <= 0)
        {
            var empty = new SKRoundRect();
            empty.SetRect(new SKRect(contentRect.Left, contentRect.Top, contentRect.Left, contentRect.Top), 0, 0);
            return empty;
        }

        var left = (long)contentRect.Left - inflation;
        var top = (long)contentRect.Top - inflation;
        var width = (long)contentRect.Width + (2L * inflation);
        var height = (long)contentRect.Height + (2L * inflation);

        // Clamped to int rather than allowed to wrap: a target rectangle near the
        // edge of the coordinate space stays where it is instead of reappearing
        // on the other side of the desktop.
        var clampedLeft = (float)Math.Clamp(left, int.MinValue, int.MaxValue);
        var clampedTop = (float)Math.Clamp(top, int.MinValue, int.MaxValue);
        var clampedRight = (float)Math.Clamp(left + width, int.MinValue, int.MaxValue);
        var clampedBottom = (float)Math.Clamp(top + height, int.MinValue, int.MaxValue);
        var rect = new SKRect(clampedLeft, clampedTop, clampedRight, clampedBottom);

        var radius = (float)(Math.Max(0, options.CornerRadiusPx) + inflation);
        var smallerSide = Math.Min(rect.Width, rect.Height);

        // A radius larger than half the shorter side would make Skia draw a
        // bowtie; clamping keeps the corners round instead of crossed.
        radius = Math.Min(radius, smallerSide / 2f);

        var round = new SKRoundRect();
        round.SetRect(rect, radius, radius);
        return round;
    }
}
