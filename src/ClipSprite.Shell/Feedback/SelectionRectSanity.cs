using ClipSprite.Platform.Windows.Overlay;

namespace ClipSprite.Shell.Feedback;

/// <summary>Why a selection rectangle was or was not trusted.</summary>
public enum SelectionRectVerdict
{
    /// <summary>Nothing suspicious; use it as the anchor.</summary>
    Trusted = 0,

    /// <summary>Width or height is zero or negative.</summary>
    Empty,

    /// <summary>One edge is smaller than the minimum a drawn selection can have.</summary>
    TooSmall,

    /// <summary>Does not intersect the window it came from - the provider reported coordinates from another frame.</summary>
    OutsideWindow,

    /// <summary>
    /// Sits exactly on the client area's top edge while the pointer is far below
    /// it: the provider answered <c>Top = 0</c> instead of the text's real position.
    /// </summary>
    ClampedToViewportTop,

    /// <summary>Same, on the left edge: the provider answered <c>Left = 0</c>.</summary>
    ClampedToViewportLeft,
}

/// <summary>Outcome of one sanity check.</summary>
/// <param name="Verdict">What was decided.</param>
/// <param name="Reason">Stable token for the log line.</param>
public readonly record struct SelectionRectCheck(SelectionRectVerdict Verdict, string Reason)
{
    /// <summary>True only for <see cref="SelectionRectVerdict.Trusted"/>.</summary>
    public bool Trusted => Verdict == SelectionRectVerdict.Trusted;
}

/// <summary>
/// Rejects selection rectangles that are structurally impossible, so the
/// overlay is never drawn in the top-left corner of the screen.
/// </summary>
/// <remarks>
/// <para>
/// Owner defect C: selecting text on a web page put the sprite in the top-left
/// corner. Some browser providers answer with the selection's position
/// relative to the document viewport (or a plain zero) instead of screen
/// coordinates; the union then starts at <c>(0, 0)</c>, which is a legal
/// rectangle and was drawn as one.
/// </para>
/// <para>
/// The pointer is the discriminator: a selection the user just made by
/// dragging or double-clicking is near the pointer. A rectangle pinned to the
/// client area's top or left edge while the pointer is a third of the client
/// area away from that edge is not a selection, whatever the provider said.
/// </para>
/// <para>
/// Pure - rectangles in, verdict out - so every branch is testable without a
/// browser, a UIA provider or a screen.
/// </para>
/// </remarks>
public static class SelectionRectSanity
{
    /// <summary>Smallest edge a real selection can have, matching the probe's own floor.</summary>
    public const int MinimumExtentPx = ClipSprite.Platform.Windows.Uia.UiaSelectionProbe.MinimumSelectionExtentPx;

    /// <summary>Side of the square used when the selection cannot be trusted.</summary>
    public const int FallbackAnchorPx = 16;

    /// <summary>Distance kept from the client area's edges by the last-resort anchor.</summary>
    public const int FallbackClientInsetPx = 24;

    /// <summary>How far from the pinned edge the pointer must be before the clamp is suspected.</summary>
    public const int PointerDivisor = 3;

    /// <summary>Clamp detection only applies when the selection is clearly narrower than half the client area, so Ctrl+A is not mistaken for a clamp.</summary>
    public const int ClampMaxWidthDivisor = 2;   // width < client width / 2

    /// <summary>Clamp detection only applies when the selection is clearly shorter than a quarter of the client area, so a full-width line is not mistaken for a clamp.</summary>
    public const int ClampMaxHeightDivisor = 4;  // height < client height / 4

    /// <summary>Checks one probe rectangle against the client area it came from.</summary>
    /// <param name="selection">The rectangle the provider reported, physical pixels.</param>
    /// <param name="client">
    /// The foreground window's client area, physical pixels - not the frame: UIA
    /// clamps to the visible content, and the frame's top edge differs from the
    /// client's by the title bar and the invisible resize border. Empty skips the
    /// window-relative checks.
    /// </param>
    /// <param name="pointer">The pointer anchor, physical pixels. Empty skips the clamp checks.</param>
    /// <param name="minimumExtentPx">Smallest acceptable edge.</param>
    public static SelectionRectCheck Check(
        PhysicalRect selection,
        PhysicalRect client,
        PhysicalRect pointer,
        int minimumExtentPx = MinimumExtentPx)
    {
        if (selection.Width <= 0 || selection.Height <= 0)
        {
            return new SelectionRectCheck(SelectionRectVerdict.Empty, "empty");
        }

        var floor = Math.Max(1, minimumExtentPx);
        if (selection.Width < floor || selection.Height < floor)
        {
            return new SelectionRectCheck(SelectionRectVerdict.TooSmall, "too-small");
        }

        if (!client.IsEmpty)
        {
            // Touching at an edge is not an intersection: a rectangle entirely
            // above or left of the client area shares no pixel with it.
            var intersects = selection.Left < client.Right
                && selection.Right > client.Left
                && selection.Top < client.Bottom
                && selection.Bottom > client.Top;

            if (!intersects)
            {
                return new SelectionRectCheck(SelectionRectVerdict.OutsideWindow, "outside-window");
            }

            if (!pointer.IsEmpty)
            {
                // Only a selection clearly smaller than the client area can be a
                // viewport clamp; a Ctrl+A or a full-width line legitimately
                // starts on the same edge the clamp would produce.
                if (selection.Top == client.Top
                    && LooksClamped(selection, client)
                    && PointerPinned(pointer, client.Top, client.Height, vertical: true))
                {
                    return new SelectionRectCheck(
                        SelectionRectVerdict.ClampedToViewportTop,
                        "clamped-top");
                }

                if (selection.Left == client.Left
                    && LooksClamped(selection, client)
                    && PointerPinned(pointer, client.Left, client.Width, vertical: false))
                {
                    return new SelectionRectCheck(
                        SelectionRectVerdict.ClampedToViewportLeft,
                        "clamped-left");
                }
            }
        }

        return new SelectionRectCheck(SelectionRectVerdict.Trusted, "trusted");
    }

    /// <summary>
    /// True only when the selection is clearly smaller than the client area, so
    /// a legitimate Ctrl+A (almost the whole area) or a full-width line is never
    /// rejected as a viewport clamp.
    /// </summary>
    private static bool LooksClamped(PhysicalRect selection, PhysicalRect client)
        => selection.Width * ClampMaxWidthDivisor < client.Width
        && selection.Height * ClampMaxHeightDivisor < client.Height;

    /// <summary>
    /// True when the pointer sits at least a third of the window's extent away
    /// from the edge the selection is pinned to.
    /// </summary>
    private static bool PointerPinned(
        PhysicalRect pointer,
        int windowOrigin,
        int windowExtent,
        bool vertical)
    {
        if (windowExtent <= 0)
        {
            return false;
        }

        // Measured from the edge the selection is pinned to, so a window that
        // starts below the screen top is handled by the same arithmetic.
        var pointerDistance = vertical
            ? pointer.Top - windowOrigin
            : pointer.Left - windowOrigin;

        return pointerDistance >= windowExtent / PointerDivisor;
    }
}
