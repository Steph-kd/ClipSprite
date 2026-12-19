using ClipSprite.Platform.Windows.Overlay;
using ClipSprite.Platform.Windows.Uia;

namespace ClipSprite.Shell.Feedback;

/// <summary>
/// Where a placement decision got its rectangle from. Every value here is a
/// claim about what actually happened, so the strings are stable tokens rather
/// than display text.
/// </summary>
public static class OverlayPlacementSource
{
    /// <summary>UI Automation answered.</summary>
    public const string Uia = "uia";

    /// <summary>UIA had nothing, so the pointer position was used.</summary>
    public const string Cursor = "cursor";

    /// <summary>Neither UIA nor the pointer worked; the foreground window's corner was used.</summary>
    public const string ForegroundWindow = "foreground-window";

    /// <summary>
    /// A rectangle was found but sits left of / above the primary monitor's
    /// origin, which this build cannot place an overlay over. Kept as its own
    /// token because it is the one fallback that is a known gap rather than a
    /// success.
    /// </summary>
    public const string NegativeCoordinates = "negative-coordinates";
}

/// <summary>Stable reason tokens for an unplaced result.</summary>
public static class OverlayPlacementReason
{
    public const string NoSelection = "no-selection";
    public const string EmptyRect = "empty-rect";
    public const string NegativeCoordinates = "negative-coordinates";
    public const string NoMonitor = "no-monitor";
}

/// <summary>Outcome of one placement attempt.</summary>
/// <param name="Placed">True only when a usable overlay rectangle came out.</param>
/// <param name="Bounds">The overlay rectangle in physical pixels; empty when unplaced.</param>
/// <param name="Source">Which path produced it, per <see cref="OverlayPlacementSource"/>.</param>
/// <param name="Reason">Null when placed; otherwise a stable token.</param>
public readonly record struct OverlayPlacementResult(
    bool Placed,
    PhysicalRect Bounds,
    string Source,
    string? Reason)
{
    /// <summary>A placement that did not happen.</summary>
    public static OverlayPlacementResult Unplaced(string source, string reason) =>
        new(false, default, source, reason);

    /// <summary>A placement that did happen.</summary>
    public static OverlayPlacementResult At(PhysicalRect bounds, string source) =>
        new(true, bounds, source, null);
}

/// <summary>
/// Turns a located target into the overlay rectangle, and records honestly
/// which of the PROJECT_PLAN 5.5 paths produced it.
/// </summary>
/// <remarks>
/// Pure: no Win32, no state, no clock. All the arithmetic lives in
/// <see cref="OverlayGeometry.Place"/>, which this reuses rather than
/// re-deriving, so the two can never disagree about the halo inflation.
/// </remarks>
public static class OverlayPlacement
{
    /// <summary>Halo thickness the product plan asks for (PROJECT_PLAN 5.6).</summary>
    public const int DefaultHaloThicknessPx = OverlayGeometry.DefaultHaloInflatePx;

    /// <summary>
    /// Places an overlay over an already-located target.
    /// </summary>
    /// <param name="target">Target rectangle in physical screen pixels.</param>
    /// <param name="source">The path that produced <paramref name="target"/>.</param>
    /// <param name="haloThicknessPx">Halo thickness in physical pixels.</param>
    public static OverlayPlacementResult FromTarget(
        PhysicalRect target,
        string source,
        int haloThicknessPx = DefaultHaloThicknessPx)
    {
        if (target.Width <= 0 || target.Height <= 0)
        {
            return OverlayPlacementResult.Unplaced(source, OverlayPlacementReason.EmptyRect);
        }

        // Not an error and not a failure of the probe: the probe found a real
        // selection, it is just off the primary monitor's origin. M0 recorded
        // this case as UNCOVERED and the honest thing is to keep saying so.
        if (target.Left < 0 || target.Top < 0)
        {
            return OverlayPlacementResult.Unplaced(
                OverlayPlacementSource.NegativeCoordinates,
                OverlayPlacementReason.NegativeCoordinates);
        }

        return OverlayPlacementResult.At(
            OverlayGeometry.Place(target.Left, target.Top, target.Width, target.Height, haloThicknessPx),
            source);
    }

    /// <summary>
    /// Places an overlay over a UIA selection probe result, keeping the probe's
    /// own source token (<c>uia-textpattern</c> / <c>uia-selectionpattern</c> /
    /// <c>uia</c>) rather than flattening it to <c>uia</c>.
    /// </summary>
    public static OverlayPlacementResult FromSelection(
        SelectionProbeResult probe,
        int haloThicknessPx = DefaultHaloThicknessPx)
    {
        if (!probe.Found)
        {
            return OverlayPlacementResult.Unplaced(
                probe.Source,
                probe.FailureReason ?? OverlayPlacementReason.NoSelection);
        }

        return FromTarget(
            new PhysicalRect(probe.Left, probe.Top, probe.Width, probe.Height),
            probe.Source,
            haloThicknessPx);
    }

    /// <summary>Placement source: the visible window under the pointer (B-7 ring 2).</summary>
    public const string PointerElementSource = "pointer-element";

    /// <summary>Placement source: sprite-only at the pointer (B-7 ring 3).</summary>
    public const string PointerSpriteOnlySource = "pointer-sprite-only";

    /// <summary>Places an overlay at the pointer, used when UIA had nothing.</summary>
    public static OverlayPlacementResult FromCursor(
        PhysicalRect cursorAnchor,
        int haloThicknessPx = DefaultHaloThicknessPx) =>
        FromTarget(cursorAnchor, OverlayPlacementSource.Cursor, haloThicknessPx);

    /// <summary>
    /// Places an overlay at the foreground window's bottom-right corner, the
    /// last resort in PROJECT_PLAN 5.5.
    /// </summary>
    public static OverlayPlacementResult FromForegroundWindow(
        PhysicalRect foregroundWindow,
        int haloThicknessPx = DefaultHaloThicknessPx)
    {
        if (foregroundWindow.Width <= 0 || foregroundWindow.Height <= 0)
        {
            return OverlayPlacementResult.Unplaced(
                OverlayPlacementSource.ForegroundWindow,
                OverlayPlacementReason.EmptyRect);
        }

        return FromTarget(foregroundWindow, OverlayPlacementSource.ForegroundWindow, haloThicknessPx);
    }

    /// <summary>
    /// The placement chain in one call (task M2-4I-R1 B-7): a trusted UIA
    /// selection, then the pointer element, then sprite-only at the pointer.
    /// The cursor square and the foreground-window fallback are gone: a halo
    /// drawn around a 48x48 square at the pointer read as "the highlight is in
    /// the wrong place", and a sprite-only frame is the honest answer when
    /// nothing trustworthy can be anchored.
    /// </summary>
    /// <param name="pointerElement">
    /// The visible window under the pointer, already accepted by
    /// <c>OverlayTargets.PointerElement</c>, or null when there is none.
    /// </param>
    public static OverlayPlacementResult Resolve(
        SelectionProbeResult probe,
        PhysicalRect cursorAnchor,
        PhysicalRect foregroundWindow,
        int haloThicknessPx = DefaultHaloThicknessPx,
        PhysicalRect? pointerElement = null)
    {
        var fromSelection = FromSelection(probe, haloThicknessPx);
        if (fromSelection.Placed || fromSelection.Source == OverlayPlacementSource.NegativeCoordinates)
        {
            return fromSelection;
        }

        if (pointerElement is { } element && !element.IsEmpty)
        {
            var fromPointer = FromTarget(element, PointerElementSource, haloThicknessPx);
            if (fromPointer.Placed)
            {
                return fromPointer;
            }
        }

        // Sprite-only: anchor on the pointer position itself (a 1x1 rect, not
        // the 48x48 square), so the log never reports a cursor-square anchor.
        var pointRect = new PhysicalRect(cursorAnchor.Left, cursorAnchor.Top, 1, 1);
        var spriteOnly = FromTarget(pointRect, PointerSpriteOnlySource, haloThicknessPx);
        if (spriteOnly.Placed)
        {
            return spriteOnly;
        }

        return OverlayPlacementResult.Unplaced(PointerSpriteOnlySource, "no-trustworthy-anchor");
    }
}
