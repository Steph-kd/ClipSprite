namespace ClipSprite.Core.Halo;

/// <summary>
/// The fade applied to the ends of a window-edge band.
/// </summary>
/// <remarks>
/// <para>
/// A band drawn along one window edge stops at the two corners. Without a fade
/// it ends on a straight cut, which reads as a rectangle drawn against the
/// edge rather than as light coming off the edge. The reference demo fades the
/// last <see cref="FadeLengthPx"/> pixels at each end with a smoothstep, and
/// that is the only shape this type produces.
/// </para>
/// <para>
/// When two bands meet at a corner their weights are combined with
/// <see cref="Math.Max"/> by the caller, never by addition: two half-lit bands
/// arriving at one pixel must look like one half-lit pixel, not a bright spot.
/// </para>
/// </remarks>
public static class HaloBandFade
{
    /// <summary>Fraction of the band's shorter side that the end fade covers.</summary>
    public const double FadeFraction = 0.18;

    /// <summary>Shortest end fade, so a 40 px band still fades instead of stepping.</summary>
    public const int MinFadeLengthPx = 16;

    /// <summary>Longest end fade, so a 4K band does not fade for a fifth of the screen.</summary>
    public const int MaxFadeLengthPx = 70;

    /// <summary>
    /// The fade length for a band <paramref name="width"/> x
    /// <paramref name="height"/> physical pixels:
    /// <c>clamp(round(0.18 * min(width, height)), 16, 70)</c>.
    /// </summary>
    public static int FadeLengthPx(int width, int height)
    {
        var shorter = Math.Min(Math.Max(0, width), Math.Max(0, height));
        var scaled = (int)Math.Round(FadeFraction * shorter, MidpointRounding.AwayFromZero);

        return Math.Clamp(scaled, MinFadeLengthPx, MaxFadeLengthPx);
    }

    /// <summary>
    /// How strongly the band is lit at <paramref name="coordinate"/> along its
    /// own axis, where the band runs from <paramref name="start"/> to
    /// <paramref name="end"/>.
    /// </summary>
    /// <param name="coordinate">Position along the band's axis, in physical pixels.</param>
    /// <param name="start">The band's first coordinate.</param>
    /// <param name="end">The band's last coordinate; may be below <paramref name="start"/>.</param>
    /// <param name="fadeLengthPx">Fade length; values below 1 are treated as 1.</param>
    /// <returns>A weight in <c>[0,1]</c>, 1 in the middle and 0 at both ends.</returns>
    public static double Weight(int coordinate, int start, int end, int fadeLengthPx)
    {
        var fade = Math.Max(1, fadeLengthPx);

        // Written so a reversed band (end < start) still measures "distance from
        // the nearest end" rather than a negative span: the two ends are ordered
        // first, so the caller does not have to hand them over low-to-high.
        var low = Math.Min(start, end);
        var high = Math.Max(start, end);
        var distance = Math.Min(coordinate - low, high - coordinate);
        var normalized = Math.Clamp(distance / (double)fade, 0.0, 1.0);

        // Smoothstep: the derivative is zero at both ends, so the fade joins the
        // fully lit middle without a visible crease.
        return normalized * normalized * (3.0 - (2.0 * normalized));
    }

    /// <summary>
    /// The weight for a point given both in-band distances, taking the larger
    /// of the horizontal and vertical fades.
    /// </summary>
    /// <param name="horizontal">Weight from the horizontal band, if that band covers the point.</param>
    /// <param name="vertical">Weight from the vertical band, if that band covers the point.</param>
    /// <remarks>
    /// <see cref="Math.Max"/> rather than addition: the corners are covered by
    /// both bands, and adding the two would make every corner twice as bright as
    /// the edge between them.
    /// </remarks>
    public static double Combine(double horizontal, double vertical) =>
        Math.Max(Math.Clamp(horizontal, 0.0, 1.0), Math.Clamp(vertical, 0.0, 1.0));
}
