namespace ClipSprite.Core.Sprites;

/// <summary>Where the sprite's box goes, in physical screen pixels.</summary>
/// <param name="Left">Left edge on the virtual desktop.</param>
/// <param name="Top">Top edge on the virtual desktop.</param>
/// <param name="Width">Box width; the image is fitted inside it by <see cref="SpriteFit"/>.</param>
/// <param name="Height">Box height.</param>
public readonly record struct SpritePlacementRect(int Left, int Top, int Width, int Height);

/// <summary>
/// The placed box together with the two degradations ADR-0004 requires to be
/// recorded rather than hidden.
/// </summary>
/// <param name="Rect">The final box, guaranteed to lie inside the work area.</param>
/// <param name="Flipped">
/// True only when the box ended up entirely to the left of the selection's left
/// edge, which is what "the sprite flipped to the other side" means.
/// </param>
/// <param name="Shrunk">
/// True only when the box came out narrower or shorter than the requested size.
/// Moving a full-size box to keep it on screen is a translation, not a shrink,
/// and does not set this.
/// </param>
/// <param name="OverlapsSelection">
/// True when the final box actually intersects the selection rectangle. Normally
/// false, because the anchor rule puts the sprite outside the selection; it
/// becomes true in the one case where neither side of the selection is a single
/// pixel wide and the sprite has nowhere else to go.
/// </param>
public readonly record struct SpritePlacementResult(
    SpritePlacementRect Rect,
    bool Flipped,
    bool Shrunk,
    bool OverlapsSelection);

/// <summary>
/// ADR-0004's anchor rule: the sprite sits just outside the selection's union
/// box, bottom-right by default, flips to the other side rather than leaving the
/// monitor, and shrinks to the available space when neither side can hold it.
/// </summary>
/// <remarks>
/// <para>
/// The anchor is the <b>outer edge</b> of the selection union, not the caret and
/// not the first line's rectangle: a three-line selection pushes the sprite down
/// to the bottom of the whole block, which is what makes the sprite look
/// attached to the text rather than to its first line.
/// </para>
/// <para>
/// "Neither side fits" used to clamp the full-size box to the work-area edge,
/// which left the sprite drawn partly over the selection and reported nothing.
/// ADR-0004 item 7 asks for a shrink to the available space plus a recorded
/// <c>shrunk</c> flag instead, so a caller can tell a readable sprite from a
/// clipped one.
/// </para>
/// <para>
/// Pure: the caller supplies the work area, so this is testable without a
/// monitor and stays correct on a layout whose primary monitor is not at 0,0 -
/// including a monitor whose coordinates are negative.
/// </para>
/// </remarks>
public static class SpritePlacement
{
    /// <summary>
    /// Places a sprite box beside a selection, shrinking it only when the work
    /// area cannot hold it at the requested size.
    /// </summary>
    /// <param name="selectionLeft">Selection union left, physical pixels.</param>
    /// <param name="selectionTop">Selection union top, physical pixels.</param>
    /// <param name="selectionWidth">Selection union width.</param>
    /// <param name="selectionHeight">Selection union height.</param>
    /// <param name="spriteWidthPx">Requested box width (the sizing rule's width).</param>
    /// <param name="spriteHeightPx">Requested box height (the sizing rule's height).</param>
    /// <param name="gapPx">Gap between the selection's outer edge and the sprite.</param>
    /// <param name="workAreaLeft">Left edge of the monitor work area.</param>
    /// <param name="workAreaTop">Top edge of the work area.</param>
    /// <param name="workAreaRight">Right edge (exclusive) of the work area.</param>
    /// <param name="workAreaBottom">Bottom edge (exclusive) of the work area.</param>
    /// <remarks>
    /// Decision order, in full:
    /// <list type="number">
    /// <item>Requested sizes are floored at 1 px and the gap at 0.</item>
    /// <item>Right side first: <c>left = selectionRight + gap</c>.</item>
    /// <item>Otherwise the left side: <c>left = selectionLeft - gap - width</c>.</item>
    /// <item>Otherwise the wider side wins, ties going right, and the width is
    /// cut to that side's available space.</item>
    /// <item>When both sides are narrower than 1 px there is no "beside" left:
    /// the box hugs the work area, may overlap the selection, and says so.</item>
    /// <item>The height is cut to the work-area height whenever that is smaller,
    /// and the box is bottom-aligned to the selection then translated inside the
    /// work area.</item>
    /// </list>
    /// The result never grows: an unshrinkable request is reported as shrunk
    /// rather than scaled up, and a work area smaller than one pixel yields 1x1.
    /// </remarks>
    public static SpritePlacementResult Place(
        int selectionLeft,
        int selectionTop,
        int selectionWidth,
        int selectionHeight,
        int spriteWidthPx,
        int spriteHeightPx,
        int gapPx,
        int workAreaLeft,
        int workAreaTop,
        int workAreaRight,
        int workAreaBottom)
    {
        var requestedWidth = Math.Max(1, spriteWidthPx);
        var requestedHeight = Math.Max(1, spriteHeightPx);
        var gap = Math.Max(0, gapPx);

        var selectionRight = selectionLeft + Math.Max(0, selectionWidth);
        var selectionBottom = selectionTop + Math.Max(0, selectionHeight);

        var workWidth = workAreaRight - workAreaLeft;
        var workHeight = workAreaBottom - workAreaTop;

        // A work area smaller than one pixel cannot hold a sprite at all. There
        // is no honest smaller answer than 1x1, and it is by definition shrunk.
        if (workWidth < 1 || workHeight < 1)
        {
            var degenerate = new SpritePlacementRect(workAreaLeft, workAreaTop, 1, 1);
            return new SpritePlacementResult(
                degenerate,
                Flipped: IsLeftOfSelection(degenerate, selectionLeft),
                Shrunk: true,
                OverlapsSelection: Overlaps(degenerate, selectionLeft, selectionTop, selectionRight, selectionBottom));
        }

        // The work area bounds the height even when a side has room for the
        // full width, so this is decided before the side is chosen.
        var height = Math.Min(requestedHeight, workHeight);
        var shrunk = height < requestedHeight;

        // Space on each side of the selection, measured from its outer edges.
        // Both can be negative: a selection is allowed to sit outside the work
        // area, and the arithmetic must stay correct when it does.
        var rightSpace = workAreaRight - (selectionRight + gap);
        var leftSpace = selectionLeft - gap - workAreaLeft;

        int width;
        int left;

        if (rightSpace >= requestedWidth)
        {
            width = requestedWidth;
            left = selectionRight + gap;
        }
        else if (leftSpace >= requestedWidth)
        {
            width = requestedWidth;
            left = selectionLeft - gap - width;
        }
        else
        {
            // Neither side fits the requested box. ADR-0004 item 7 says shrink to
            // the available space; the roomier side is the one worth shrinking
            // into, and a tie goes right so the default anchor wins.
            var useRight = rightSpace >= leftSpace;
            var space = useRight ? rightSpace : leftSpace;

            if (space >= 1)
            {
                width = Math.Min(requestedWidth, space);
                left = useRight ? selectionRight + gap : selectionLeft - gap - width;
                shrunk = true;
            }
            else
            {
                // Both sides are narrower than one pixel, so there is no "beside"
                // to anchor to. The sprite hugs the work-area edge nearest the
                // selection and is allowed to cover it; the overlap flag records
                // that, rather than the caller having to guess from coordinates.
                width = Math.Min(requestedWidth, workWidth);
                left = Math.Clamp(selectionRight + gap, workAreaLeft, workAreaRight - width);
                shrunk = true;
            }
        }

        // Bottom-aligned to the selection, then translated inside the work area.
        // A translation is not a shrink: the box keeps its size.
        var top = Math.Clamp(
            selectionBottom - height,
            workAreaTop,
            Math.Max(workAreaTop, workAreaBottom - height));

        // Final guarantee: the box lies inside the work area on both axes.
        left = Math.Clamp(left, workAreaLeft, Math.Max(workAreaLeft, workAreaRight - width));

        var rect = new SpritePlacementRect(left, top, width, height);

        return new SpritePlacementResult(
            rect,
            Flipped: IsLeftOfSelection(rect, selectionLeft),
            Shrunk: shrunk,
            OverlapsSelection: Overlaps(rect, selectionLeft, selectionTop, selectionRight, selectionBottom));
    }

    /// <summary>
    /// True when the box lies entirely to the left of the selection's left edge.
    /// </summary>
    /// <remarks>
    /// Derived from the final rectangle rather than from the branch that placed
    /// it, so "flipped" and "the sprite is on the other side" can never disagree.
    /// </remarks>
    private static bool IsLeftOfSelection(SpritePlacementRect rect, int selectionLeft) =>
        rect.Left + rect.Width <= selectionLeft;

    private static bool Overlaps(
        SpritePlacementRect rect,
        int selectionLeft,
        int selectionTop,
        int selectionRight,
        int selectionBottom) =>
        rect.Left < selectionRight
        && rect.Left + rect.Width > selectionLeft
        && rect.Top < selectionBottom
        && rect.Top + rect.Height > selectionTop;
}
