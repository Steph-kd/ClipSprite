namespace ClipSprite.Core.Sprites;

/// <summary>
/// Where an image is drawn inside a box, in the box's own coordinate space.
/// </summary>
/// <param name="X">Left offset from the box's left edge, in pixels.</param>
/// <param name="Y">Top offset from the box's top edge, in pixels.</param>
/// <param name="Width">Drawn width in pixels; never larger than the box.</param>
/// <param name="Height">Drawn height in pixels; never larger than the box.</param>
public readonly record struct SpriteFitRect(int X, int Y, int Width, int Height);

/// <summary>
/// Fits an image of arbitrary aspect ratio inside the square box
/// <see cref="SpriteSizing"/> produces, without distorting it.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="SpriteSizing"/> deliberately returns a square outer box: the sprite
/// height follows the content height (ADR-0004), and a square box keeps the halo
/// and the anchor arithmetic simple. Built-in emoji are square, so the
/// distinction never showed up in Task 0.2B-1. A user-supplied 2:1 screenshot
/// does show it: drawing it into the square box with a plain
/// <c>Stretch = Fill</c> would stretch it vertically to twice its natural height.
/// </para>
/// <para>
/// This function is the one place that decides the drawn rectangle, and it
/// preserves the aspect ratio by construction: one scale factor, computed as
/// <c>min(boxW/naturalW, boxH/naturalH)</c>, is applied to both axes. The result
/// is then centred in the box. Nothing here fills the box in both directions
/// unless the image is already the box's aspect ratio.
/// </para>
/// <para>
/// Pure: no SkiaSharp, no window, no clock. The renderer calls it and passes the
/// result straight to <c>SKCanvas.DrawImage(image, source, destination)</c>, which
/// is a plain blit with no stretch mode involved.
/// </para>
/// </remarks>
public static class SpriteFit
{
    private static int _invalidInputCount;

    /// <summary>
    /// How many calls fell back to 1x1 because an argument was unusable.
    /// Reported by the demo so a silent degradation cannot hide in a log.
    /// </summary>
    public static int InvalidInputCount => Volatile.Read(ref _invalidInputCount);

    /// <summary>Clears the invalid-input counter. Used between demo runs.</summary>
    public static void ResetInvalidInputCount() => Interlocked.Exchange(ref _invalidInputCount, 0);

    /// <summary>
    /// Fits a <paramref name="naturalWidthPx"/> x <paramref name="naturalHeightPx"/>
    /// image inside <paramref name="boxWidthPx"/> x <paramref name="boxHeightPx"/>.
    /// </summary>
    /// <returns>
    /// The drawn rectangle, relative to the box's top-left corner. A 1x1
    /// rectangle at (0,0) when an argument is zero or negative - degenerate
    /// input never throws, because it arrives from an image file, not from code.
    /// </returns>
    public static SpriteFitRect FitWithin(
        int boxWidthPx,
        int boxHeightPx,
        int naturalWidthPx,
        int naturalHeightPx) =>
        FitWithin(
            boxWidthPx,
            boxHeightPx,
            naturalWidthPx,
            naturalHeightPx,
            out _);

    /// <summary>
    /// Double-precision overload, so a caller holding a measured size (a DPI
    /// scale, a layout bound) can fit it before rounding to pixels.
    /// </summary>
    /// <remarks>
    /// This is also the entry point the non-finite check lives in: an
    /// <see cref="int"/> can never be NaN or infinite, but a double can, and
    /// silently propagating one would produce a NaN destination rectangle that
    /// Skia draws as nothing at all.
    /// </remarks>
    public static SpriteFitRect FitWithin(
        double boxWidthPx,
        double boxHeightPx,
        double naturalWidthPx,
        double naturalHeightPx) =>
        FitWithin(boxWidthPx, boxHeightPx, naturalWidthPx, naturalHeightPx, out _);

    /// <summary>
    /// The fitting rule itself, also reporting whether the input had to be
    /// rejected.
    /// </summary>
    /// <param name="invalidInput">
    /// True when the call fell back to 1x1. The caller uses this to record the
    /// event; the counter above records it for callers that do not.
    /// </param>
    public static SpriteFitRect FitWithin(
        double boxWidthPx,
        double boxHeightPx,
        double naturalWidthPx,
        double naturalHeightPx,
        out bool invalidInput)
    {
        invalidInput = false;

        if (!IsUsable(boxWidthPx) || !IsUsable(boxHeightPx) ||
            !IsUsable(naturalWidthPx) || !IsUsable(naturalHeightPx))
        {
            invalidInput = true;
            Interlocked.Increment(ref _invalidInputCount);
            return new SpriteFitRect(0, 0, 1, 1);
        }

        // One scale for both axes: this is the whole "do not stretch" guarantee.
        var scale = Math.Min(boxWidthPx / naturalWidthPx, boxHeightPx / naturalHeightPx);

        var width = RoundToPixels(naturalWidthPx * scale, boxWidthPx);
        var height = RoundToPixels(naturalHeightPx * scale, boxHeightPx);

        var boxWidth = RoundToPixels(boxWidthPx, boxWidthPx);
        var boxHeight = RoundToPixels(boxHeightPx, boxHeightPx);

        return new SpriteFitRect(
            (boxWidth - width) / 2,
            (boxHeight - height) / 2,
            width,
            height);
    }

    private static bool IsUsable(double value) => double.IsFinite(value) && value > 0;

    /// <summary>
    /// Rounds a fitted length to whole pixels, never letting it exceed the box.
    /// </summary>
    /// <remarks>
    /// Rounding can push a length one pixel past the box when the image and the
    /// box share an aspect ratio; clamping afterwards keeps the drawn rectangle
    /// inside its frame, which is what the centring arithmetic assumes.
    /// </remarks>
    private static int RoundToPixels(double value, double limit)
    {
        var rounded = (int)Math.Round(value, MidpointRounding.AwayFromZero);
        var ceiling = (int)Math.Round(limit, MidpointRounding.AwayFromZero);
        return Math.Clamp(rounded, 1, Math.Max(1, ceiling));
    }
}
