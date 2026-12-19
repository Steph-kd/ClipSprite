namespace ClipSprite.Core.Sprites;

/// <summary>Which measurement the sprite height was derived from.</summary>
/// <remarks>
/// Recorded on every result so a caller can tell "the selection's real height"
/// from "a guess based on the font size" from "no text at all". ADR-0004 makes
/// the distinction mandatory: the fallbacks are acceptable degradations, but
/// silently presenting an estimate as a measurement is not.
/// </remarks>
public enum SpriteSizeMetric
{
    /// <summary>The union of the selection's bounding rectangles.</summary>
    SelectionUnion = 0,

    /// <summary>Font size in points times a line count, because the selection was degenerate.</summary>
    FontSizeEstimate = 1,

    /// <summary>The focused element's bounding rectangle, because no text pattern was available.</summary>
    ElementHeight = 2,

    /// <summary>No text content; the fixed 64 px baseline is used.</summary>
    None = 3,
}

/// <summary>Which limit, if any, cut the sprite down.</summary>
public enum SpriteSizeClamp
{
    /// <summary>The requested ratio fits inside the allowed range.</summary>
    None = 0,

    /// <summary>Raised to the 24 px floor.</summary>
    Min = 1,

    /// <summary>Lowered to the 256 px ceiling.</summary>
    Max = 2,
}

/// <summary>Everything the caller measured, before any policy is applied.</summary>
/// <param name="SelectionUnionHeightPx">
/// Height of the union of every rectangle the selection reports, in physical
/// pixels. For a three-line selection this is the whole block, not one line.
/// </param>
/// <param name="SelectionUnionWidthPx">Width of that same union.</param>
/// <param name="RectangleCount">How many rectangles the provider returned.</param>
/// <param name="LineCount">Line count, when the provider reports one.</param>
/// <param name="FontSizePoints">Font size in points, when the provider reports one.</param>
/// <param name="ElementHeightPx">Height of the focused element's bounding rectangle.</param>
/// <param name="Dpi">Monitor DPI in effect where the selection lives.</param>
public readonly record struct SpriteMeasurements(
    double SelectionUnionHeightPx,
    double SelectionUnionWidthPx,
    int RectangleCount,
    int LineCount,
    double? FontSizePoints,
    double? ElementHeightPx,
    uint Dpi)
{
    /// <summary>True when the selection reported no usable area.</summary>
    public bool IsDegenerate => SelectionUnionHeightPx <= 0 || SelectionUnionWidthPx <= 0;
}

/// <summary>The sprite geometry a caller should use, and how it was decided.</summary>
/// <param name="HeightPx">Final sprite height in physical pixels.</param>
/// <param name="WidthPx">Final sprite width in physical pixels.</param>
/// <param name="GapPx">Gap between the content edge and the sprite.</param>
/// <param name="Metric">Which measurement produced the baseline.</param>
/// <param name="Clamp">Which limit cut the result, if any.</param>
/// <param name="BaseHeightPx">The baseline before the ratio was applied.</param>
/// <param name="Ratio">The ratio that was applied.</param>
public readonly record struct SpriteSize(
    int HeightPx,
    int WidthPx,
    int GapPx,
    SpriteSizeMetric Metric,
    SpriteSizeClamp Clamp,
    double BaseHeightPx,
    double Ratio);

/// <summary>
/// Turns a UIA measurement into the sprite's on-screen size, following ADR-0004.
/// </summary>
/// <remarks>
/// <para>
/// The rule that motivates this type: a fixed 96 px sprite looks enormous next
/// to a 12 px filename in Explorer and tiny next to a 48 pt Word heading. The
/// sprite therefore scales with the content it belongs to, and the baseline for
/// that is the height of the whole selection - a three-line selection gets a
/// three-line-tall sprite, not a one-line one.
/// </para>
/// <para>
/// Pure by design: no window, no UIA, no clock. Every branch below is reachable
/// from a unit test, which is what lets a machine with one monitor layout
/// verify rules that the live desktop never exercises.
/// </para>
/// </remarks>
public static class SpriteSizing
{
    /// <summary>Default "follow the content size" ratio (ADR-0004 item 3).</summary>
    public const double DefaultRatio = 1.60;

    /// <summary>Smallest ratio a user may set.</summary>
    public const double MinimumRatio = 0.60;

    /// <summary>Largest ratio a user may set.</summary>
    public const double MaximumRatio = 2.00;

    /// <summary>Floor for the final height, in physical pixels.</summary>
    public const int MinimumHeightPx = 24;

    /// <summary>Ceiling for the final height, in physical pixels.</summary>
    public const int MaximumHeightPx = 256;

    /// <summary>Baseline used when there is no text content at all.</summary>
    public const double NoContentBaselinePx = 64.0;

    private const double PointsPerInch = 72.0;
    private const double DefaultDpi = 96.0;
    private const double GapRatio = 0.10;
    private const int MinimumGapPx = 2;
    private const int MaximumGapPx = 16;

    /// <summary>
    /// Computes the sprite size for <paramref name="measurements"/>.
    /// </summary>
    /// <param name="measurements">What the caller measured with UIA.</param>
    /// <param name="ratio">
    /// The user's relative size, 0.60-2.00. Out-of-range values are clamped to
    /// the allowed band rather than rejected: the setting is a slider.
    /// </param>
    /// <param name="followContent">
    /// When false the caller wants a fixed pixel height and
    /// <paramref name="fixedHeightPx"/> is used instead; the metric still
    /// records what was measured, because the gap still depends on it.
    /// </param>
    /// <param name="fixedHeightPx">Fixed height used when <paramref name="followContent"/> is false.</param>
    public static SpriteSize Compute(
        SpriteMeasurements measurements,
        double ratio = DefaultRatio,
        bool followContent = true,
        int fixedHeightPx = 96)
    {
        var (baseHeight, metric) = ResolveBaseline(measurements);

        var effectiveRatio = double.IsFinite(ratio)
            ? Math.Clamp(ratio, MinimumRatio, MaximumRatio)
            : DefaultRatio;

        var requested = followContent ? baseHeight * effectiveRatio : fixedHeightPx;

        var clamped = SpriteSizeClamp.None;
        if (requested < MinimumHeightPx)
        {
            requested = MinimumHeightPx;
            clamped = SpriteSizeClamp.Min;
        }
        else if (requested > MaximumHeightPx)
        {
            requested = MaximumHeightPx;
            clamped = SpriteSizeClamp.Max;
        }

        var heightPx = (int)Math.Round(requested, MidpointRounding.AwayFromZero);
        if (heightPx < MinimumHeightPx)
        {
            heightPx = MinimumHeightPx;
            clamped = SpriteSizeClamp.Min;
        }
        else if (heightPx > MaximumHeightPx)
        {
            heightPx = MaximumHeightPx;
            clamped = SpriteSizeClamp.Max;
        }

        return new SpriteSize(
            heightPx,
            heightPx,
            ComputeGap(baseHeight),
            metric,
            clamped,
            baseHeight,
            effectiveRatio);
    }

    /// <summary>
    /// The gap between the content edge and the sprite: 10% of the baseline,
    /// held between 2 and 16 px.
    /// </summary>
    /// <remarks>
    /// Proportional to the baseline rather than fixed, because a 2 px gap reads
    /// as touching a 12 px line and a 16 px gap is a canyon next to it; the
    /// clamp keeps a very tall selection from producing a gap that looks like a
    /// layout bug.
    /// </remarks>
    public static int ComputeGap(double baseHeightPx)
    {
        if (!double.IsFinite(baseHeightPx) || baseHeightPx <= 0)
        {
            return MinimumGapPx;
        }

        var gap = (int)Math.Round(baseHeightPx * GapRatio, MidpointRounding.AwayFromZero);
        return Math.Clamp(gap, MinimumGapPx, MaximumGapPx);
    }

    /// <summary>
    /// Picks the baseline height and records where it came from, in the order
    /// ADR-0004 item 2 allows: the selection union, then the font size, then the
    /// element rectangle, then the no-content constant.
    /// </summary>
    private static (double BaseHeight, SpriteSizeMetric Metric) ResolveBaseline(SpriteMeasurements measurements)
    {
        if (!measurements.IsDegenerate)
        {
            return (measurements.SelectionUnionHeightPx, SpriteSizeMetric.SelectionUnion);
        }

        var lines = Math.Max(1, measurements.LineCount);
        if (measurements.FontSizePoints is > 0 and var points)
        {
            var dpi = measurements.Dpi == 0 ? DefaultDpi : measurements.Dpi;
            var lineHeight = points * dpi / PointsPerInch;
            return (lineHeight * lines, SpriteSizeMetric.FontSizeEstimate);
        }

        if (measurements.ElementHeightPx is > 0 and var elementHeight)
        {
            return (elementHeight, SpriteSizeMetric.ElementHeight);
        }

        return (NoContentBaselinePx, SpriteSizeMetric.None);
    }
}
