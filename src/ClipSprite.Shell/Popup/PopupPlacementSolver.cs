namespace ClipSprite.Shell.Popup;

/// <summary>A rectangle on the virtual desktop, in pixels.</summary>
/// <param name="Left">Left edge; may be negative on a monitor placed left of the primary one.</param>
/// <param name="Top">Top edge; may be negative for the same reason.</param>
/// <param name="Width">Width in pixels.</param>
/// <param name="Height">Height in pixels.</param>
public readonly record struct PopupArea(int Left, int Top, int Width, int Height)
{
    /// <summary>Exclusive right edge.</summary>
    public int Right => Left + Width;

    /// <summary>Exclusive bottom edge.</summary>
    public int Bottom => Top + Height;
}

/// <summary>A point on the virtual desktop, in pixels.</summary>
/// <param name="X">Screen x.</param>
/// <param name="Y">Screen y.</param>
public readonly record struct PopupPoint(int X, int Y);

/// <summary>The position the user last dragged the popup to.</summary>
/// <param name="HasValue">False when the popup has never been dragged.</param>
/// <param name="Left">Saved left edge.</param>
/// <param name="Top">Saved top edge.</param>
public readonly record struct PopupSavedPosition(bool HasValue, int Left, int Top)
{
    /// <summary>Nothing has been dragged yet, so the popup follows the cursor.</summary>
    public static PopupSavedPosition None { get; } = new(false, 0, 0);
}

/// <summary>The resolved position of the history popup.</summary>
/// <param name="Left">Left edge to apply to the window.</param>
/// <param name="Top">Top edge to apply to the window.</param>
/// <param name="FromSavedPosition">True when the position came from the last drag rather than the cursor.</param>
/// <param name="Clamped">True when the requested position had to be pulled back on screen.</param>
public readonly record struct PopupPlacement(int Left, int Top, bool FromSavedPosition, bool Clamped);

/// <summary>
/// Decides where the history popup opens (task book §2.6 R6 / U6).
/// </summary>
/// <remarks>
/// Before this, every open re-derived the position from the mouse, so the popup
/// jumped around and could not be dragged anywhere for good. The rule now is:
/// a position the user dragged to wins, everything else still follows the
/// cursor, and both are clamped into the work area so a popup dragged to a
/// monitor that was later unplugged cannot end up off screen.
/// </remarks>
public static class PopupPlacementSolver
{
    /// <summary>How far the right edge of the popup sits left of the cursor.</summary>
    public const int CursorOffsetX = 24;

    /// <summary>How far above the cursor the bottom edge of the popup sits.</summary>
    public const int CursorOffsetY = 12;

    /// <summary>Gap kept between the popup and the edge of the work area.</summary>
    public const int EdgeMarginPx = 8;

    /// <summary>Resolves the popup's position for one open.</summary>
    public static PopupPlacement Solve(
        PopupSavedPosition saved,
        PopupArea workArea,
        int popupWidth,
        int popupHeight,
        PopupPoint cursor)
    {
        int left;
        int top;

        if (saved.HasValue)
        {
            left = saved.Left;
            top = saved.Top;
        }
        else
        {
            // Above the cursor and right-aligned with it: the popup is normally
            // opened from the tray, which lives at the bottom-right corner.
            left = cursor.X - popupWidth + CursorOffsetX;
            top = cursor.Y - popupHeight - CursorOffsetY;
        }

        var clampedLeft = ClampAxis(left, workArea.Left, workArea.Width, popupWidth);
        var clampedTop = ClampAxis(top, workArea.Top, workArea.Height, popupHeight);

        return new PopupPlacement(
            clampedLeft,
            clampedTop,
            saved.HasValue,
            clampedLeft != left || clampedTop != top);
    }

    /// <summary>
    /// Keeps <paramref name="value"/> within <c>[start, start + size - extent]</c>,
    /// and inside the area even when the popup is larger than it.
    /// </summary>
    private static int ClampAxis(int value, int start, int size, int extent)
    {
        var inset = EdgeMarginPx;
        var min = start + inset;
        var max = start + size - extent - inset;

        if (max < min)
        {
            // The work area is smaller than the popup (a very narrow monitor):
            // fall back to the unsqueezed edge rather than an impossible range.
            min = start;
            max = Math.Max(start, start + size - extent);
        }

        return Math.Clamp(value, min, max);
    }
}
