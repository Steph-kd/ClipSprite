using ClipSprite.Platform.Windows.Overlay;
using Xunit;

namespace ClipSprite.Platform.Tests;

/// <summary>
/// Covers the placement arithmetic for monitors this machine does not have.
/// </summary>
/// <remarks>
/// The two displays here are at (0,0) and (1920,0), and the task book forbids
/// rearranging them, so the negative-origin cases cannot be exercised with a
/// real window. They are exercised here instead, which is the substitute
/// evidence for the UNCOVERED physical negative-coordinate case.
/// </remarks>
public sealed class OverlayGeometryTests
{
    [Fact]
    public void Place_zero_inflate_keeps_the_target_rectangle()
    {
        var placed = OverlayGeometry.Place(100, 200, 320, 200, 0);

        Assert.Equal(new PhysicalRect(100, 200, 320, 200), placed);
    }

    [Fact]
    public void Place_inflates_every_side_by_the_halo_thickness()
    {
        var placed = OverlayGeometry.Place(100, 200, 320, 200, 24);

        Assert.Equal(76, placed.Left);
        Assert.Equal(176, placed.Top);
        Assert.Equal(368, placed.Width);
        Assert.Equal(248, placed.Height);
    }

    [Fact]
    public void Place_defaults_to_the_plan_halo_thickness()
    {
        var placed = OverlayGeometry.Place(0, 0, 100, 100);

        Assert.Equal(OverlayGeometry.DefaultHaloInflatePx, 24);
        Assert.Equal(new PhysicalRect(-24, -24, 148, 148), placed);
    }

    [Theory]
    // A monitor to the left of the primary one: the origin is negative and must
    // stay negative. Clamping to 0 here would put the halo on the wrong screen.
    [InlineData(-1920, 0, -1944, -24)]
    // A monitor up and to the left: both coordinates negative.
    [InlineData(-3840, -200, -3864, -224)]
    // A window straddling the seam between monitor 2 and monitor 1.
    [InlineData(-100, 0, -124, -24)]
    public void Place_preserves_negative_origins(int left, int top, int expectedLeft, int expectedTop)
    {
        var placed = OverlayGeometry.Place(left, top, 320, 200, 24);

        Assert.Equal(expectedLeft, placed.Left);
        Assert.Equal(expectedTop, placed.Top);
        Assert.Equal(expectedLeft + 368, placed.Right);
        Assert.Equal(expectedTop + 248, placed.Bottom);
    }

    [Fact]
    public void Place_does_not_truncate_a_large_negative_origin_into_unsigned_space()
    {
        // If any step went through uint, -2_000_000_000 would come back as a
        // huge positive number (or wrap). It must survive as a negative int.
        var placed = OverlayGeometry.Place(-2_000_000_000, -1_500_000_000, 320, 200, 24);

        Assert.Equal(-2_000_000_024, placed.Left);
        Assert.Equal(-1_500_000_024, placed.Top);
        Assert.True(placed.Left < 0);
        Assert.True(placed.Top < 0);
        Assert.True(placed.Width > 0);
    }

    [Fact]
    public void Place_does_not_clamp_a_negative_origin_towards_zero()
    {
        var placed = OverlayGeometry.Place(-1, -1, 10, 10, 24);

        Assert.Equal(-25, placed.Left);
        Assert.Equal(-25, placed.Top);
        Assert.NotEqual(0, placed.Left);
    }

    [Fact]
    public void Place_accepts_the_smallest_representable_origin_with_a_small_halo()
    {
        var placed = OverlayGeometry.Place(int.MinValue / 2, int.MinValue / 2, 16, 16, 1);

        Assert.Equal((int.MinValue / 2) - 1, placed.Left);
        Assert.Equal((int.MinValue / 2) - 1, placed.Top);
    }

    [Fact]
    public void Place_rejects_a_placement_that_would_not_fit_in_32_bit_pixels()
    {
        var ex = Assert.Throws<ArgumentOutOfRangeException>(
            () => OverlayGeometry.Place(int.MinValue + 1, 0, 320, 200, 24));

        Assert.Equal("inflatePx", ex.ParamName);
    }

    [Fact]
    public void Place_returns_an_empty_rectangle_at_the_anchor_for_an_empty_target()
    {
        var placed = OverlayGeometry.Place(-1920, 0, 0, 200, 24);

        Assert.True(placed.IsEmpty);
        Assert.Equal(-1920, placed.Left);
        Assert.Equal(0, placed.Top);
    }

    // A negative LEFT is legitimate (a monitor with a negative origin) and must
    // not throw; only a negative extent or a negative halo is a caller bug.
    [Theory]
    [InlineData(-1, 100)]
    [InlineData(100, -1)]
    public void Place_rejects_negative_extents(int width, int height)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => OverlayGeometry.Place(0, 0, width, height, 24));
    }

    [Fact]
    public void Place_rejects_a_negative_halo()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => OverlayGeometry.Place(-1920, 0, 100, 100, -1));
    }

    [Fact]
    public void Place_accepts_a_negative_anchor()
    {
        var placed = OverlayGeometry.Place(-1920, -200, 100, 100, 24);

        Assert.Equal(-1944, placed.Left);
        Assert.Equal(-224, placed.Top);
        Assert.Equal(148, placed.Width);
        Assert.Equal(148, placed.Height);
    }

    [Theory]
    [InlineData(24.0, 96u, 24)]
    [InlineData(24.0, 120u, 30)]
    [InlineData(24.0, 144u, 36)]
    [InlineData(24.0, 192u, 48)]
    [InlineData(1.5, 120u, 2)]
    public void ScaleDipToPixels_matches_windows_scaling(double dip, uint dpi, int expected)
    {
        Assert.Equal(expected, OverlayGeometry.ScaleDipToPixels(dip, dpi));
    }

    [Fact]
    public void ScaleDipToPixels_rejects_zero_dpi()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => OverlayGeometry.ScaleDipToPixels(24, 0));
    }

    [Fact]
    public void Intersects_understands_negative_rectangles()
    {
        var leftMonitor = new PhysicalRect(-1920, 0, 1920, 1080);
        var primary = new PhysicalRect(0, 0, 1920, 1080);
        var straddling = new PhysicalRect(-100, 100, 320, 200);

        Assert.True(OverlayGeometry.Intersects(straddling, leftMonitor));
        Assert.True(OverlayGeometry.Intersects(straddling, primary));
        Assert.False(OverlayGeometry.Intersects(new PhysicalRect(-5000, 0, 100, 100), leftMonitor));
    }

    [Fact]
    public void Intersects_does_not_count_a_touching_edge()
    {
        Assert.False(OverlayGeometry.Intersects(new PhysicalRect(0, 0, 10, 10), new PhysicalRect(10, 0, 10, 10)));
    }

    [Fact]
    public void IsVisibleOnAnyMonitor_reports_an_off_screen_overlay()
    {
        var monitors = new[] { new PhysicalRect(0, 0, 1920, 1080), new PhysicalRect(1920, 0, 1920, 1080) };

        Assert.True(OverlayGeometry.IsVisibleOnAnyMonitor(new PhysicalRect(-100, 0, 320, 200), monitors));
        Assert.False(OverlayGeometry.IsVisibleOnAnyMonitor(new PhysicalRect(-9000, 0, 320, 200), monitors));
    }

    [Fact]
    public void PhysicalRect_reports_edges_and_area_for_negative_origins()
    {
        var rect = new PhysicalRect(-3840, -200, 320, 200);

        Assert.Equal(-3520, rect.Right);
        Assert.Equal(0, rect.Bottom);
        Assert.Equal(64000L, rect.Area);
        Assert.False(rect.IsEmpty);
    }
}
