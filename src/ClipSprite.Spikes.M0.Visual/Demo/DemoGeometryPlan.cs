using System.IO;
using ClipSprite.Core.Sprites;
using ClipSprite.Platform.Windows.Overlay;

namespace ClipSprite.Spikes.M0.Visual.Demo;

/// <summary>
/// The one place a demo frame's geometry is decided.
/// </summary>
/// <remarks>
/// <para>
/// Before Task 0.2B-2R the demo computed the box size, fitted the image into it
/// and placed it inside <see cref="DemoLiveOverlay"/>, and reported those
/// numbers in <c>metrics.json</c> only. <c>selection.json</c> carried the
/// selection and the raw UIA detail but none of the sizing or placement
/// decisions, so the delivered evidence could not answer "how big was the
/// sprite and where did it go" on its own.
/// </para>
/// <para>
/// The plan is built once, before anything is written or drawn, and is the
/// single source for both JSON documents. That is also what makes the shrink
/// correct: the order below re-fits the image into the <b>final</b> box, so a
/// shrunken box gets an image fitted to the shrunken box rather than a
/// full-size image drawn past its own edge.
/// </para>
/// <list type="number">
/// <item><see cref="SpriteSizing.Compute"/> turns the measured union into the
/// requested box (ADR-0004 items 2-4).</item>
/// <item><see cref="SpritePlacement.Place"/> turns that request into the final
/// box, shrinking it when the work area cannot hold it (ADR-0004 item 7).</item>
/// <item><see cref="SpriteFit.FitWithin"/> fits the picture into that final box,
/// preserving its aspect ratio.</item>
/// </list>
/// </remarks>
/// <param name="Size">The sizing result: requested box, metric, gap, ratio.</param>
/// <param name="Placement">The final box and its <c>flipped</c>/<c>shrunk</c>/<c>overlapsSelection</c> flags.</param>
/// <param name="Fit">Where the ink is drawn inside the final box.</param>
/// <param name="NaturalWidth">The sprite image's own width, in pixels.</param>
/// <param name="NaturalHeight">The sprite image's own height, in pixels.</param>
internal sealed record DemoGeometryPlan(
    SpriteSize Size,
    SpritePlacementResult Placement,
    SpriteFitRect Fit,
    int NaturalWidth,
    int NaturalHeight)
{
    /// <summary>Ratio the fitted ink's width bears to its height.</summary>
    private double FittedAspect => (double)Fit.Width / Fit.Height;

    /// <summary>Ratio the picture's own width bears to its height.</summary>
    private double NaturalAspect => (double)NaturalWidth / NaturalHeight;

    /// <summary>
    /// True when the fitted ink's aspect ratio departs from the picture's own
    /// by more than the 2% already used elsewhere in this project.
    /// </summary>
    internal bool Stretched => Math.Abs(NaturalAspect - FittedAspect) > 0.02;

    /// <summary>
    /// Builds the plan for one demo frame.
    /// </summary>
    /// <param name="selection">The selection union, in physical screen pixels.</param>
    /// <param name="rectangleCount">How many rectangles the provider returned for the selection.</param>
    /// <param name="dpi">Monitor DPI where the selection lives.</param>
    /// <param name="naturalWidth">The sprite image's own width.</param>
    /// <param name="naturalHeight">The sprite image's own height.</param>
    /// <param name="workAreaLeft">Work-area left edge; the demo passes the screen origin.</param>
    /// <param name="workAreaTop">Work-area top edge.</param>
    /// <param name="workAreaRight">Work-area right edge (exclusive).</param>
    /// <param name="workAreaBottom">Work-area bottom edge (exclusive).</param>
    internal static DemoGeometryPlan Create(
        PhysicalRect selection,
        int rectangleCount,
        uint dpi,
        int naturalWidth,
        int naturalHeight,
        int workAreaLeft,
        int workAreaTop,
        int workAreaRight,
        int workAreaBottom)
    {
        var measurements = new SpriteMeasurements(
            SelectionUnionHeightPx: selection.Height,
            SelectionUnionWidthPx: selection.Width,
            RectangleCount: rectangleCount,
            LineCount: 0,
            FontSizePoints: null,
            ElementHeightPx: null,
            Dpi: dpi);

        var size = SpriteSizing.Compute(measurements);

        var placement = SpritePlacement.Place(
            selection.Left,
            selection.Top,
            selection.Width,
            selection.Height,
            size.WidthPx,
            size.HeightPx,
            size.GapPx,
            workAreaLeft,
            workAreaTop,
            workAreaRight,
            workAreaBottom);

        // Fitted into the final box, not into the requested one: if the box was
        // shrunk, a fit against the requested size would draw outside it.
        var fit = SpriteFit.FitWithin(
            placement.Rect.Width,
            placement.Rect.Height,
            naturalWidth,
            naturalHeight);

        return new DemoGeometryPlan(size, placement, fit, naturalWidth, naturalHeight);
    }

    /// <summary>
    /// The <c>geometry</c> object of <c>selection.json</c>, and the shape
    /// <c>metrics.json</c> must agree with.
    /// </summary>
    /// <remarks>
    /// Column layout is deliberate: <c>requested*</c> is what the sizing rule
    /// asked for, <c>box*</c> is the final placed box, and <c>spriteWidth</c> /
    /// <c>spriteHeight</c> are the ink actually drawn inside that box. The three
    /// pairs are different numbers whenever the sprite is shrunk, and reading
    /// one as another is the mistake this layout makes visible.
    /// </remarks>
    internal Dictionary<string, object?> ToSelectionGeometryJson() => new()
    {
        ["metric"] = Size.Metric.ToString(),
        ["baseHeight"] = Round(Size.BaseHeightPx),
        ["ratio"] = Round(Size.Ratio),
        ["gap"] = Size.GapPx,
        ["requestedWidth"] = Size.WidthPx,
        ["requestedHeight"] = Size.HeightPx,
        ["spriteWidth"] = Fit.Width,
        ["spriteHeight"] = Fit.Height,
        ["boxLeft"] = Placement.Rect.Left,
        ["boxTop"] = Placement.Rect.Top,
        ["boxWidth"] = Placement.Rect.Width,
        ["boxHeight"] = Placement.Rect.Height,
        ["flipped"] = Placement.Flipped,
        ["shrunk"] = Placement.Shrunk,
        ["overlapsSelection"] = Placement.OverlapsSelection,
        ["stretched"] = Stretched,
    };

    /// <summary>
    /// The <c>sizing</c>, <c>sprite</c> and <c>placement</c> objects of
    /// <c>metrics.json</c>, copied from this plan rather than recomputed.
    /// </summary>
    /// <remarks>
    /// Every value here is the same expression <see cref="ToSelectionGeometryJson"/>
    /// uses, so the two documents cannot disagree unless this method is edited
    /// separately - which is the point of returning them from one object.
    /// </remarks>
    internal Dictionary<string, object?> ToMetricsSizing() => new()
    {
        ["ratio"] = Round(Size.Ratio),
        ["baselinePx"] = Round(Size.BaseHeightPx),
        ["requestedWidthPx"] = Size.WidthPx,
        ["requestedHeightPx"] = Size.HeightPx,
        ["boxWidthPx"] = Placement.Rect.Width,
        ["boxHeightPx"] = Placement.Rect.Height,
        ["gapPx"] = Size.GapPx,
        ["metric"] = Size.Metric.ToString(),
        ["clamp"] = Size.Clamp.ToString(),
    };

    internal Dictionary<string, object?> ToMetricsSprite(string? spritePath, string spriteSource) => new()
    {
        ["source"] = spriteSource,
        ["path"] = spritePath is null ? null : Path.GetFullPath(spritePath),
        ["naturalWidthPx"] = NaturalWidth,
        ["naturalHeightPx"] = NaturalHeight,
        ["fittedWidthPx"] = Fit.Width,
        ["fittedHeightPx"] = Fit.Height,
        ["naturalAspect"] = Round(NaturalAspect),
        ["fittedAspect"] = Round(FittedAspect),
        ["stretched"] = Stretched,
    };

    internal Dictionary<string, object?> ToMetricsPlacement() => new()
    {
        ["left"] = Placement.Rect.Left,
        ["top"] = Placement.Rect.Top,
        ["width"] = Placement.Rect.Width,
        ["height"] = Placement.Rect.Height,
        ["flipped"] = Placement.Flipped,
        ["shrunk"] = Placement.Shrunk,
        ["overlapsSelection"] = Placement.OverlapsSelection,
        ["anchor"] = "bottom-right of the selection union, gap = clamp(round(0.10 x baseline), 2, 16); "
            + "shrunk to the roomier side when neither side holds the requested box",
    };

    private static double Round(double value) => Math.Round(value, 3, MidpointRounding.AwayFromZero);
}
