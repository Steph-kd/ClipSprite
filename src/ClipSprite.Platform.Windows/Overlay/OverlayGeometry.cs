namespace ClipSprite.Platform.Windows.Overlay;

/// <summary>
/// Pure geometry for placing a click-through feedback overlay over a target
/// rectangle.
/// </summary>
/// <remarks>
/// Kept free of Win32, WPF and any state so it can be unit-tested against the
/// cases this machine cannot produce: the two monitors here are laid out at
/// <c>(0,0)</c> and <c>(1920,0)</c>, so there is no monitor with a negative
/// origin to exercise the real window code with. Every arithmetic step below
/// therefore happens in <see cref="int"/> or <see cref="long"/>, never in
/// unsigned space, and nothing is clamped towards zero: a target at
/// <c>(-3840, -200)</c> must stay at <c>(-3840, -200)</c>.
/// </remarks>
public static class OverlayGeometry
{
    /// <summary>Halo thickness the product plan asks for (PROJECT_PLAN 5.6).</summary>
    public const int DefaultHaloInflatePx = 24;

    private const double DipPerInch = 96.0;

    /// <summary>
    /// Places the overlay so that it covers <paramref name="width"/> x
    /// <paramref name="height"/> anchored at (<paramref name="left"/>,
    /// <paramref name="top"/>), grown by <paramref name="inflatePx"/> on every
    /// side for the halo stroke.
    /// </summary>
    /// <param name="left">Target left edge in physical pixels; may be negative.</param>
    /// <param name="top">Target top edge in physical pixels; may be negative.</param>
    /// <param name="width">Target width in physical pixels.</param>
    /// <param name="height">Target height in physical pixels.</param>
    /// <param name="inflatePx">Halo thickness in physical pixels.</param>
    /// <returns>
    /// The overlay rectangle in physical pixels. An empty target yields an empty
    /// overlay at the same anchor rather than a rectangle at the origin.
    /// </returns>
    public static PhysicalRect Place(
        int left,
        int top,
        int width,
        int height,
        int inflatePx = DefaultHaloInflatePx)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(width);
        ArgumentOutOfRangeException.ThrowIfNegative(height);
        ArgumentOutOfRangeException.ThrowIfNegative(inflatePx);

        if (width == 0 || height == 0)
        {
            return new PhysicalRect(left, top, 0, 0);
        }

        // Widened to long first: subtracting the halo from a left edge near
        // int.MinValue, or doubling the halo onto a 4K width, would otherwise
        // wrap. The result must still be representable as int to be usable.
        var placedLeft = (long)left - inflatePx;
        var placedTop = (long)top - inflatePx;
        var placedWidth = (long)width + (2L * inflatePx);
        var placedHeight = (long)height + (2L * inflatePx);

        if (placedLeft is < int.MinValue or > int.MaxValue ||
            placedTop is < int.MinValue or > int.MaxValue ||
            placedWidth > int.MaxValue ||
            placedHeight > int.MaxValue)
        {
            throw new ArgumentOutOfRangeException(
                nameof(inflatePx),
                "the placed overlay rectangle does not fit in 32-bit physical pixel coordinates");
        }

        return new PhysicalRect((int)placedLeft, (int)placedTop, (int)placedWidth, (int)placedHeight);
    }

    /// <summary>
    /// Converts a device-independent-pixel length to physical pixels for
    /// <paramref name="dpi"/>, rounding halves away from zero.
    /// </summary>
    /// <remarks>
    /// Only used for the WPF route, whose layout input is in DIPs; the Win32
    /// route works in physical pixels throughout and must not call this.
    /// </remarks>
    public static int ScaleDipToPixels(double dip, uint dpi)
    {
        if (dpi == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(dpi), "dpi must be non-zero");
        }

        return (int)Math.Round(dip * dpi / DipPerInch, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// True when the two rectangles share at least one pixel. Touching edges do
    /// not count.
    /// </summary>
    public static bool Intersects(PhysicalRect a, PhysicalRect b) =>
        a.Left < b.Right && b.Left < a.Right && a.Top < b.Bottom && b.Top < a.Bottom;

    /// <summary>
    /// True when any part of <paramref name="rect"/> is covered by one of
    /// <paramref name="monitors"/>. A fully off-screen overlay is not an error
    /// (the product still places it), but it is worth reporting.
    /// </summary>
    public static bool IsVisibleOnAnyMonitor(PhysicalRect rect, IEnumerable<PhysicalRect> monitors)
    {
        ArgumentNullException.ThrowIfNull(monitors);

        foreach (var monitor in monitors)
        {
            if (Intersects(rect, monitor))
            {
                return true;
            }
        }

        return false;
    }
}
