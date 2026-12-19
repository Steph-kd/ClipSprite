using ClipSprite.Platform.Windows.Uia;
using Xunit;

namespace ClipSprite.Platform.Tests;

/// <summary>
/// The caret threshold that Task 0.2B-1 declared but never applied.
/// </summary>
/// <remarks>
/// <para>
/// <c>UiaSelectionProbe.MinimumSelectionExtentPx</c> existed in 0.2B-1, but the
/// filter in the probe accepted every rectangle with a positive width and
/// height, so a one-pixel caret came back as a found selection and the sprite
/// was anchored to it. The audit that found this (F3) could not be fixed inside
/// the probe alone, because the spikes had their own copy of the classifier;
/// the rule now lives in <see cref="SelectionUnionCalculator"/> and is tested
/// here against the four shapes that actually occur.
/// </para>
/// <para>
/// The end-to-end cases - a real caret in a real edit control, a provider that
/// splits one line into two rectangles - need live applications this machine
/// cannot drive, so the rule is pinned at the pure function and the spike
/// re-measures the live paths.
/// </para>
/// </remarks>
public sealed class SelectionUnionCalculatorTests
{
    private static SelectionRect Rect(double left, double top, double width, double height) =>
        new(left, top, width, height);

    [Fact]
    public void One_pixel_caret_is_not_a_selection()
    {
        // A collapsed range at the end of a 20 px line: the shape a real
        // TextPattern caret reports.
        var union = SelectionUnionCalculator.Combine([Rect(100, 200, 1, 20)]);

        Assert.False(union.Found);
        Assert.True(union.Degenerate);
        Assert.Equal(0, union.UsableRectangleCount);
        Assert.Equal(1, union.RectangleCount);
        Assert.Equal(0, union.Width);
        Assert.Equal(0, union.Height);
    }

    [Fact]
    public void Two_pixel_vertical_selection_is_a_selection()
    {
        // The thinnest legitimate selection: vertical text. It must survive,
        // otherwise the threshold has simply moved the bug.
        var union = SelectionUnionCalculator.Combine([Rect(100, 200, 2, 20)]);

        Assert.True(union.Found);
        Assert.False(union.Degenerate);
        Assert.Equal(1, union.UsableRectangleCount);
        Assert.Equal(2, union.Width, 6);
        Assert.Equal(20, union.Height, 6);
        Assert.Equal(100, union.Left, 6);
        Assert.Equal(200, union.Top, 6);
    }

    [Fact]
    public void Three_line_selection_unions_to_the_whole_block()
    {
        // Line boxes overlap by 5 px (23 px tall, 18 px apart), which is what a
        // real multi-line selection looks like. The union must therefore be
        // taller than one line and shorter than the sum of the lines - the two
        // mistakes ADR-0004 names.
        var rectangles = new[]
        {
            Rect(10, 100, 300, 23),
            Rect(10, 118, 280, 23),
            Rect(10, 136, 120, 23),
        };

        var union = SelectionUnionCalculator.Combine(rectangles);

        Assert.True(union.Found);
        Assert.Equal(3, union.RectangleCount);
        Assert.Equal(3, union.UsableRectangleCount);

        var firstLineHeight = 23;
        var sumOfLineHeights = 69;

        Assert.Equal(59, union.Height, 6);
        Assert.NotEqual(firstLineHeight, union.Height, 6);
        Assert.NotEqual(sumOfLineHeights, union.Height, 6);

        // The union spans the widest line, not the last one.
        Assert.Equal(300, union.Width, 6);
        Assert.Equal(100, union.Top, 6);
    }

    [Fact]
    public void Two_fragments_on_one_line_are_two_rectangles_and_no_line_count()
    {
        // A provider may split one visual line into two rectangles (a tab stop,
        // a bidirectional run). That is two rectangles on one line, and the old
        // code called the rectangle count the line count.
        var rectangles = new[]
        {
            Rect(10, 300, 120, 20),
            Rect(140, 300, 80, 20),
        };

        var union = SelectionUnionCalculator.Combine(rectangles);

        Assert.True(union.Found);
        Assert.Equal(2, union.RectangleCount);
        Assert.Equal(2, union.UsableRectangleCount);
        Assert.Equal(20, union.Height, 6);
        Assert.Equal(210, union.Width, 6);
    }

    [Fact]
    public void Empty_rectangle_list_is_nothing_selected_rather_than_degenerate()
    {
        var none = SelectionUnionCalculator.Combine([]);
        var nullList = SelectionUnionCalculator.Combine(null);

        Assert.False(none.Found);
        Assert.False(none.Degenerate);
        Assert.Equal(0, none.RectangleCount);

        Assert.False(nullList.Found);
        Assert.False(nullList.Degenerate);
    }

    [Fact]
    public void Caret_beside_a_real_selection_does_not_drag_the_union_to_zero()
    {
        // The threshold is per rectangle: a trailing 1 px caret fragment must
        // be dropped while the rest of the selection still produces a halo.
        var union = SelectionUnionCalculator.Combine(
        [
            Rect(10, 100, 300, 20),
            Rect(310, 100, 1, 20),
        ]);

        Assert.True(union.Found);
        Assert.False(union.Degenerate);
        Assert.Equal(300, union.Width, 6);
        Assert.Equal(1, union.UsableRectangleCount);
        Assert.Equal(2, union.RectangleCount);
    }

    [Fact]
    public void Non_finite_rectangles_are_dropped_instead_of_poisoning_the_union()
    {
        var union = SelectionUnionCalculator.Combine(
        [
            Rect(10, 100, 200, 20),
            Rect(double.NaN, 100, 200, 20),
            Rect(10, double.PositiveInfinity, 200, 20),
        ]);

        Assert.True(union.Found);
        Assert.Equal(1, union.UsableRectangleCount);
        Assert.Equal(10, union.Left, 6);
        Assert.Equal(200, union.Width, 6);
    }

    [Fact]
    public void Threshold_below_one_is_raised_to_one()
    {
        // Zero-extent rectangles are never selections, whatever the caller asks.
        var union = SelectionUnionCalculator.Combine([Rect(10, 10, 0, 0)], minimumExtentPx: 0);

        Assert.False(union.Found);
        Assert.True(union.Degenerate);
    }
}
