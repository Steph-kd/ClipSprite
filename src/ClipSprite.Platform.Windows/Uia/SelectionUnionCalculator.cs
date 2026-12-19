namespace ClipSprite.Platform.Windows.Uia;

/// <summary>
/// The union of the rectangles a selection reports, after the caret filter.
/// </summary>
/// <param name="Found">True when at least one rectangle survived the filter.</param>
/// <param name="Degenerate">
/// True when rectangles were reported but every one of them was rejected as
/// too small to be a selection. A caret is the common case.
/// </param>
/// <param name="Left">Left edge of the union, in the provider's coordinate space.</param>
/// <param name="Top">Top edge of the union.</param>
/// <param name="Width">Width of the union.</param>
/// <param name="Height">Height of the union.</param>
/// <param name="RectangleCount">How many rectangles the provider returned in total.</param>
/// <param name="UsableRectangleCount">How many of them passed the minimum-extent filter.</param>
public readonly record struct SelectionUnion(
    bool Found,
    bool Degenerate,
    double Left,
    double Top,
    double Width,
    double Height,
    int RectangleCount,
    int UsableRectangleCount);

/// <summary>
/// Turns the rectangle list a UIA text range reports into the single rectangle
/// the sprite is anchored to, applying the caret threshold.
/// </summary>
/// <remarks>
/// <para>
/// UIA reports a collapsed selection - a caret - as a real range with a real
/// rectangle, typically 1-2 px wide. Accepting that rectangle would draw a halo
/// around a caret, which is the same class of mistake as drawing one around a
/// guess. Every rectangle narrower or shorter than
/// <see cref="UiaSelectionProbe.MinimumSelectionExtentPx"/> is therefore
/// rejected, in this one place, so the TextPattern path, the SelectionPattern
/// path and the descendant walk all obey the same rule.
/// </para>
/// <para>
/// The threshold is applied per rectangle, not to the union: a two-line
/// selection can legitimately report a 2 px wide rectangle for a trailing
/// character on its own line (vertical text gives the same shape), and that
/// rectangle must not drag the union out of existence.
/// </para>
/// <para>
/// Two pixels and not one: a vertical text selection is the thinnest
/// legitimate selection, and it is wider than a caret. The tests pin both
/// sides of that line - 1x20 is rejected, 2x20 is accepted.
/// </para>
/// <para>
/// Pure: no UIA, no clock, no window. The live providers this machine cannot
/// drive (a 1 px caret in another process, a provider that splits one visual
/// line into two rectangles) are exercised through this function instead.
/// </para>
/// </remarks>
public static class SelectionUnionCalculator
{
    /// <summary>
    /// Unions <paramref name="rectangles"/>, dropping every rectangle whose
    /// width or height is below <paramref name="minimumExtentPx"/>.
    /// </summary>
    /// <param name="rectangles">Rectangles as the provider reported them, in any order.</param>
    /// <param name="minimumExtentPx">
    /// Smallest width and height accepted as a real selection, in physical
    /// pixels. Values below 1 are raised to 1: a zero-extent rectangle is never
    /// a selection.
    /// </param>
    public static SelectionUnion Combine(
        IReadOnlyList<SelectionRect>? rectangles,
        int minimumExtentPx = UiaSelectionProbe.MinimumSelectionExtentPx)
    {
        var threshold = Math.Max(1, minimumExtentPx);

        if (rectangles is null || rectangles.Count == 0)
        {
            // No range at all: this is "nothing selected", not a caret.
            return new SelectionUnion(false, false, 0, 0, 0, 0, 0, 0);
        }

        var left = double.MaxValue;
        var top = double.MaxValue;
        var right = double.MinValue;
        var bottom = double.MinValue;
        var usable = 0;

        foreach (var rectangle in rectangles)
        {
            // A provider with a bug must not be able to poison the union with
            // NaN: Math.Min/Max propagate it silently and every later comparison
            // against the result would be false.
            if (!double.IsFinite(rectangle.Left) ||
                !double.IsFinite(rectangle.Top) ||
                !double.IsFinite(rectangle.Width) ||
                !double.IsFinite(rectangle.Height))
            {
                continue;
            }

            if (rectangle.Width < threshold || rectangle.Height < threshold)
            {
                continue;
            }

            usable++;
            left = Math.Min(left, rectangle.Left);
            top = Math.Min(top, rectangle.Top);
            right = Math.Max(right, rectangle.Left + rectangle.Width);
            bottom = Math.Max(bottom, rectangle.Top + rectangle.Height);
        }

        if (usable == 0)
        {
            return new SelectionUnion(false, true, 0, 0, 0, 0, rectangles.Count, 0);
        }

        return new SelectionUnion(
            true,
            false,
            left,
            top,
            right - left,
            bottom - top,
            rectangles.Count,
            usable);
    }
}
