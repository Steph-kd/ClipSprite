using ClipSprite.Core.Sprites;
using Xunit;

namespace ClipSprite.Core.Tests;

/// <summary>
/// ADR-0004's sizing rules. These matter because the rule exists to stop a
/// fixed 96 px sprite looking wrong next to both a 12 px filename and a 48 pt
/// heading; a regression here is invisible until someone copies text of an
/// unusual size.
/// </summary>
public class SpriteSizingTests
{
    private static SpriteMeasurements Selection(double height, double width = 400, int rects = 1, int lines = 1) =>
        new(height, width, rects, lines, null, null, 96);

    [Fact]
    public void Single_line_20px_at_default_ratio_is_32px()
    {
        var size = SpriteSizing.Compute(Selection(20));

        Assert.Equal(32, size.HeightPx);
        Assert.Equal(32, size.WidthPx);
        Assert.Equal(SpriteSizeMetric.SelectionUnion, size.Metric);
        Assert.Equal(SpriteSizeClamp.None, size.Clamp);
    }

    [Fact]
    public void Three_lines_60px_at_default_ratio_is_96px()
    {
        var size = SpriteSizing.Compute(Selection(60, rects: 3, lines: 3));

        Assert.Equal(96, size.HeightPx);
        Assert.Equal(SpriteSizeMetric.SelectionUnion, size.Metric);
        Assert.Equal(60.0, size.BaseHeightPx);
    }

    [Fact]
    public void Ten_lines_200px_is_clamped_to_the_ceiling()
    {
        var size = SpriteSizing.Compute(Selection(200, rects: 10, lines: 10));

        Assert.Equal(SpriteSizing.MaximumHeightPx, size.HeightPx);
        Assert.Equal(SpriteSizeClamp.Max, size.Clamp);
    }

    [Fact]
    public void A_three_line_selection_never_collapses_to_the_first_line()
    {
        // The whole point of the union: three 20 px lines measure 60, so the
        // sprite is three times the single-line sprite, not equal to it.
        var single = SpriteSizing.Compute(Selection(20));
        var three = SpriteSizing.Compute(Selection(60, rects: 3, lines: 3));

        Assert.Equal(32, single.HeightPx);
        Assert.Equal(96, three.HeightPx);
        Assert.True(three.HeightPx >= single.HeightPx * 2);
    }

    [Fact]
    public void A_three_line_70px_union_produces_112px_and_not_the_23px_first_line()
    {
        // The derivation, not the answer, is what has to be tested: 70 px of
        // union at the default 160% ratio gives 70 x 1.6 = 112 px. The first
        // line on its own is 23 px and would give 37 px, so a sprite sized from
        // one line instead of the union is off by a factor of three - which is
        // exactly the mistake ADR-0004 item 2 exists to prevent.
        var threeLines = SpriteSizing.Compute(Selection(70, rects: 3, lines: 3));
        var firstLine = SpriteSizing.Compute(Selection(23));

        Assert.Equal(112, threeLines.HeightPx);
        Assert.Equal(SpriteSizeMetric.SelectionUnion, threeLines.Metric);
        Assert.NotEqual(firstLine.HeightPx, threeLines.HeightPx);
        Assert.Equal(37, firstLine.HeightPx);

        // The inputs those two results came from, so the arithmetic is auditable
        // from the test alone.
        Assert.Equal(70.0, threeLines.BaseHeightPx);
        Assert.Equal(1.6, threeLines.Ratio);
        Assert.Equal(SpriteSizeClamp.None, threeLines.Clamp);
        Assert.Equal(23.0, firstLine.BaseHeightPx);
    }

    [Theory]
    [InlineData(8.0, 96u, 24)]   // 8 pt = 10.67 px, x1.6 = 17.1 -> raised to the 24 px floor
    [InlineData(12.0, 96u, 26)]  // 12 pt = 16 px, x1.6 = 25.6 -> 26
    [InlineData(48.0, 96u, 102)] // 48 pt = 64 px, x1.6 = 102.4 -> 102
    public void Font_size_estimate_converts_points_through_dpi(double points, uint dpi, int expected)
    {
        var measurements = new SpriteMeasurements(
            SelectionUnionHeightPx: 0,
            SelectionUnionWidthPx: 0,
            RectangleCount: 1,
            LineCount: 1,
            FontSizePoints: points,
            ElementHeightPx: null,
            Dpi: dpi);

        var size = SpriteSizing.Compute(measurements);

        Assert.Equal(SpriteSizeMetric.FontSizeEstimate, size.Metric);
        Assert.Equal(expected, size.HeightPx);
    }

    [Fact]
    public void Font_size_estimate_at_200_percent_dpi_uses_the_scaled_line_height()
    {
        // 12 pt at 192 dpi (200%) = 32 px per line; two lines = 64 px; x1.6 = 102.4 -> 102.
        var measurements = new SpriteMeasurements(0, 0, 1, 2, 12.0, null, 192);

        var size = SpriteSizing.Compute(measurements);

        Assert.Equal(SpriteSizeMetric.FontSizeEstimate, size.Metric);
        Assert.Equal(64.0, size.BaseHeightPx);
        Assert.Equal(102, size.HeightPx);
    }

    [Fact]
    public void A_degenerate_selection_falls_back_to_the_element_height()
    {
        // No font size available, so the element rectangle is the last real
        // measurement before giving up.
        var measurements = new SpriteMeasurements(0, 0, 0, 0, null, 20.0, 96);

        var size = SpriteSizing.Compute(measurements);

        Assert.Equal(SpriteSizeMetric.ElementHeight, size.Metric);
        Assert.Equal(32, size.HeightPx);
    }

    [Fact]
    public void No_text_content_uses_the_fixed_baseline_and_says_so()
    {
        var measurements = new SpriteMeasurements(0, 0, 0, 0, null, null, 96);

        var size = SpriteSizing.Compute(measurements);

        Assert.Equal(SpriteSizeMetric.None, size.Metric);
        Assert.Equal(64.0, size.BaseHeightPx);
        Assert.Equal(102, size.HeightPx);
    }

    [Fact]
    public void A_tiny_baseline_is_raised_to_the_floor()
    {
        var size = SpriteSizing.Compute(Selection(5));

        Assert.Equal(SpriteSizing.MinimumHeightPx, size.HeightPx);
        Assert.Equal(SpriteSizeClamp.Min, size.Clamp);
    }

    [Fact]
    public void The_gap_is_ten_percent_of_the_baseline_and_is_bounded()
    {
        Assert.Equal(2, SpriteSizing.ComputeGap(20));    // 2 px, at the floor
        Assert.Equal(6, SpriteSizing.ComputeGap(60));    // 6 px
        Assert.Equal(16, SpriteSizing.ComputeGap(400));  // 40 -> ceiling 16
        Assert.Equal(2, SpriteSizing.ComputeGap(0));     // degenerate input
    }

    [Fact]
    public void A_fixed_size_ignores_the_baseline_but_still_reports_it()
    {
        var size = SpriteSizing.Compute(Selection(60), ratio: 1.6, followContent: false, fixedHeightPx: 64);

        Assert.Equal(64, size.HeightPx);
        Assert.Equal(SpriteSizeMetric.SelectionUnion, size.Metric);
        Assert.Equal(60.0, size.BaseHeightPx);
    }

    [Theory]
    [InlineData(0.1, SpriteSizing.MinimumRatio)]
    [InlineData(5.0, SpriteSizing.MaximumRatio)]
    public void An_out_of_range_ratio_is_clamped_to_the_allowed_band(double requested, double expected)
    {
        var size = SpriteSizing.Compute(Selection(100), requested);

        Assert.Equal(expected, size.Ratio);
    }

    [Fact]
    public void A_non_finite_ratio_falls_back_to_the_default()
    {
        var size = SpriteSizing.Compute(Selection(20), double.NaN);

        Assert.Equal(SpriteSizing.DefaultRatio, size.Ratio);
        Assert.Equal(32, size.HeightPx);
    }

    [Fact]
    public void Zero_dpi_still_produces_a_usable_size()
    {
        // A provider can report a monitor with no DPI yet; treating 0 as 96
        // keeps the estimate finite instead of producing NaN.
        var measurements = new SpriteMeasurements(0, 0, 1, 1, 12.0, null, 0);

        var size = SpriteSizing.Compute(measurements);

        Assert.True(size.HeightPx > 0);
        Assert.Equal(26, size.HeightPx);
    }
}
