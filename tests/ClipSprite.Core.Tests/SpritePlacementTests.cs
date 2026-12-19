using ClipSprite.Core.Sprites;
using Xunit;

namespace ClipSprite.Core.Tests;

/// <summary>
/// ADR-0004's anchor rule, tested away from any monitor.
/// </summary>
/// <remarks>
/// The four cases that predate Task 0.2B-2R are kept with their numbers
/// unchanged; only the call shape moved to the result-bearing entry point. The
/// cases added here are the ones ADR-0004 item 7 makes mandatory and that the
/// previous implementation silently got wrong: "neither side fits" must shrink
/// and say so, and the result must stay inside a work area whose origin is not
/// 0,0.
/// </remarks>
public sealed class SpritePlacementTests
{
    private const int WorkLeft = 0;
    private const int WorkTop = 0;
    private const int WorkRight = 1920;
    private const int WorkBottom = 1080;

    [Fact]
    public void Sprite_sits_to_the_right_of_the_selection_bottom_aligned()
    {
        var result = SpritePlacement.Place(
            selectionLeft: 100,
            selectionTop: 200,
            selectionWidth: 300,
            selectionHeight: 70,
            spriteWidthPx: 112,
            spriteHeightPx: 112,
            gapPx: 7,
            WorkLeft,
            WorkTop,
            WorkRight,
            WorkBottom);

        Assert.False(result.Flipped);
        Assert.Equal(407, result.Rect.Left);
        Assert.Equal(158, result.Rect.Top);
        Assert.Equal(112, result.Rect.Width);
        Assert.Equal(112, result.Rect.Height);
    }

    [Fact]
    public void Sprite_flips_to_the_left_when_the_right_edge_is_too_close()
    {
        var result = SpritePlacement.Place(
            // Right edge of the selection is 1900, so 1900 + 4 + 64 would end at
            // 1968, past the 1920 work area: the sprite has to mirror.
            selectionLeft: 1750,
            selectionTop: 200,
            selectionWidth: 150,
            selectionHeight: 40,
            spriteWidthPx: 64,
            spriteHeightPx: 64,
            gapPx: 4,
            WorkLeft,
            WorkTop,
            WorkRight,
            WorkBottom);

        Assert.True(result.Flipped);
        Assert.Equal(1682, result.Rect.Left);
        Assert.True(
            result.Rect.Left + result.Rect.Width <= 1750,
            "the flipped sprite must not overlap the selection");
    }

    [Fact]
    public void Sprite_is_kept_inside_the_work_area_at_the_bottom_edge()
    {
        var result = SpritePlacement.Place(
            selectionLeft: 100,
            selectionTop: 1050,
            selectionWidth: 300,
            selectionHeight: 40,
            spriteWidthPx: 64,
            spriteHeightPx: 64,
            gapPx: 4,
            WorkLeft,
            WorkTop,
            WorkRight,
            WorkBottom);

        Assert.True(result.Rect.Top >= WorkTop, $"top={result.Rect.Top}");
        Assert.True(
            result.Rect.Top + result.Rect.Height <= WorkBottom,
            $"bottom={result.Rect.Top + result.Rect.Height}");
    }

    [Fact]
    public void Default_gap_follows_the_ten_percent_rule()
    {
        // ADR-0004: gap = clamp(round(0.10 x baseline), 2, 16).
        Assert.Equal(2, SpriteSizing.ComputeGap(23));
        Assert.Equal(7, SpriteSizing.ComputeGap(70));
        Assert.Equal(16, SpriteSizing.ComputeGap(400));
        Assert.Equal(2, SpriteSizing.ComputeGap(1));
    }

    // --- ADR-0004 item 7: flip, or shrink and record it ----------------------

    [Fact]
    public void A_full_size_box_on_the_right_is_not_flipped_and_not_shrunk()
    {
        var result = SpritePlacement.Place(
            selectionLeft: 100,
            selectionTop: 200,
            selectionWidth: 300,
            selectionHeight: 70,
            spriteWidthPx: 112,
            spriteHeightPx: 112,
            gapPx: 7,
            WorkLeft,
            WorkTop,
            WorkRight,
            WorkBottom);

        Assert.False(result.Flipped);
        Assert.False(result.Shrunk);
        Assert.False(result.OverlapsSelection);
        Assert.Equal(112, result.Rect.Width);
        Assert.Equal(112, result.Rect.Height);
    }

    [Fact]
    public void A_box_that_does_not_fit_on_the_right_flips_left_without_shrinking()
    {
        var result = SpritePlacement.Place(
            selectionLeft: 1750,
            selectionTop: 200,
            selectionWidth: 150,
            selectionHeight: 40,
            spriteWidthPx: 64,
            spriteHeightPx: 64,
            gapPx: 4,
            WorkLeft,
            WorkTop,
            WorkRight,
            WorkBottom);

        Assert.True(result.Flipped);
        Assert.False(result.Shrunk);
        Assert.Equal(64, result.Rect.Width);
        Assert.Equal(64, result.Rect.Height);
    }

    [Fact]
    public void A_box_that_fits_on_neither_side_shrinks_to_the_wider_side()
    {
        // Right side has 32 px (1920 - 1880 - 8), left side has 40 px
        // (48 - 8 - 0). The left is wider, so the box shrinks to 40 and lands
        // flush against the work-area edge instead of being clipped by it.
        var result = SpritePlacement.Place(
            selectionLeft: 48,
            selectionTop: 200,
            selectionWidth: 1832,
            selectionHeight: 40,
            spriteWidthPx: 100,
            spriteHeightPx: 100,
            gapPx: 8,
            WorkLeft,
            WorkTop,
            WorkRight,
            WorkBottom);

        Assert.True(result.Shrunk);
        Assert.True(result.Flipped);
        Assert.Equal(40, result.Rect.Width);
        Assert.Equal(0, result.Rect.Left);
        Assert.True(result.Rect.Left >= WorkLeft, $"left={result.Rect.Left}");
        Assert.True(
            result.Rect.Left + result.Rect.Width <= WorkRight,
            $"right={result.Rect.Left + result.Rect.Width}");
        Assert.True(
            result.Rect.Left + result.Rect.Width <= 48,
            "the shrunk box must still be on the left of the selection");
    }

    [Fact]
    public void The_roomier_side_wins_when_neither_side_fits()
    {
        // Right side has 150 px, left side has 92 px. Both are smaller than the
        // requested 200, so the box must be cut - into the right side, because
        // it is the wider one and the default anchor is the right.
        var result = SpritePlacement.Place(
            selectionLeft: 100,
            selectionTop: 200,
            selectionWidth: 1662,
            selectionHeight: 40,
            spriteWidthPx: 200,
            spriteHeightPx: 100,
            gapPx: 8,
            WorkLeft,
            WorkTop,
            WorkRight,
            WorkBottom);

        Assert.True(result.Shrunk);
        Assert.False(result.Flipped);
        Assert.Equal(150, result.Rect.Width);
        Assert.Equal(1770, result.Rect.Left);
        Assert.Equal(WorkRight, result.Rect.Left + result.Rect.Width);
        Assert.True(
            result.Rect.Width > 92,
            "the wider side (150 px) must beat the narrower one (92 px)");
    }

    [Fact]
    public void A_work_area_shorter_than_the_requested_height_shrinks_the_height()
    {
        var result = SpritePlacement.Place(
            selectionLeft: 100,
            selectionTop: 200,
            selectionWidth: 300,
            selectionHeight: 40,
            spriteWidthPx: 100,
            spriteHeightPx: 400,
            gapPx: 8,
            0,
            0,
            1920,
            300);

        Assert.True(result.Shrunk);
        Assert.Equal(100, result.Rect.Width);
        Assert.Equal(300, result.Rect.Height);
        Assert.True(result.Rect.Top >= 0, $"top={result.Rect.Top}");
        Assert.True(result.Rect.Top + result.Rect.Height <= 300, $"bottom={result.Rect.Top + result.Rect.Height}");
        Assert.False(result.OverlapsSelection);
    }

    [Fact]
    public void When_neither_side_is_a_pixel_wide_the_box_overlaps_and_reports_it()
    {
        // Selection 4..104 with a 4 px gap inside a 100 px work area: the right
        // side is -8 px and the left side is 0 px. There is no "beside" left, so
        // the box hugs the work area and is allowed to cover the selection. It
        // must still come back inside the work area and must not throw.
        var result = SpritePlacement.Place(
            selectionLeft: 4,
            selectionTop: 10,
            selectionWidth: 100,
            selectionHeight: 20,
            spriteWidthPx: 140,
            spriteHeightPx: 64,
            gapPx: 4,
            0,
            0,
            100,
            100);

        Assert.True(result.Shrunk);
        Assert.True(result.OverlapsSelection);
        Assert.True(result.Rect.Width >= 1, $"width={result.Rect.Width}");
        Assert.True(result.Rect.Height >= 1, $"height={result.Rect.Height}");
        Assert.True(result.Rect.Left >= 0, $"left={result.Rect.Left}");
        Assert.True(result.Rect.Top >= 0, $"top={result.Rect.Top}");
        Assert.True(result.Rect.Left + result.Rect.Width <= 100, $"right={result.Rect.Left + result.Rect.Width}");
        Assert.True(result.Rect.Top + result.Rect.Height <= 100, $"bottom={result.Rect.Top + result.Rect.Height}");
        Assert.False(result.Flipped, "a box that covers the selection is not on its left");
    }

    [Fact]
    public void A_work_area_smaller_than_one_pixel_yields_a_single_pixel_and_says_shrunk()
    {
        // A zero-width work area (a collapsed monitor rectangle) has no room for
        // anything; the honest answer is 1x1 at its origin, flagged as shrunk.
        var result = SpritePlacement.Place(
            selectionLeft: 100,
            selectionTop: 200,
            selectionWidth: 300,
            selectionHeight: 70,
            spriteWidthPx: 112,
            spriteHeightPx: 112,
            gapPx: 8,
            50,
            60,
            50,
            60);

        Assert.True(result.Shrunk);
        Assert.Equal(1, result.Rect.Width);
        Assert.Equal(1, result.Rect.Height);
        Assert.Equal(50, result.Rect.Left);
        Assert.Equal(60, result.Rect.Top);
    }

    [Fact]
    public void A_work_area_with_negative_coordinates_is_respected()
    {
        // A monitor to the left of the primary has a negative origin. The flip
        // decision and the containment guarantee must not assume 0,0. The
        // selection here ends exactly at the work area's right edge, so the only
        // way to place the sprite is to the left of it - and every coordinate
        // involved is negative.
        var result = SpritePlacement.Place(
            selectionLeft: -300,
            selectionTop: -150,
            selectionWidth: 300,
            selectionHeight: 70,
            spriteWidthPx: 100,
            spriteHeightPx: 100,
            gapPx: 8,
            -1920,
            -200,
            0,
            880);

        Assert.True(result.Flipped);
        Assert.False(result.Shrunk);
        Assert.Equal(-408, result.Rect.Left);
        Assert.True(result.Rect.Left >= -1920, $"left={result.Rect.Left}");
        Assert.True(result.Rect.Left + result.Rect.Width <= 0, $"right={result.Rect.Left + result.Rect.Width}");
        Assert.True(result.Rect.Top >= -200, $"top={result.Rect.Top}");
        Assert.True(result.Rect.Top + result.Rect.Height <= 880, $"bottom={result.Rect.Top + result.Rect.Height}");
        Assert.True(
            result.Rect.Left + result.Rect.Width <= -300,
            "the flipped box must be on the left of a selection that itself has a negative origin");
    }

    [Fact]
    public void A_box_that_exactly_fills_the_available_space_is_not_shrunk()
    {
        // The right side offers exactly 1513 px. A box of 1513 px fits; the
        // equality must not be mistaken for an overflow and reported as a shrink.
        var exact = SpritePlacement.Place(
            selectionLeft: 100,
            selectionTop: 200,
            selectionWidth: 300,
            selectionHeight: 70,
            spriteWidthPx: 1513,
            spriteHeightPx: 1080,
            gapPx: 7,
            WorkLeft,
            WorkTop,
            WorkRight,
            WorkBottom);

        Assert.False(exact.Shrunk);
        Assert.Equal(1513, exact.Rect.Width);
        Assert.Equal(1080, exact.Rect.Height);
        Assert.Equal(WorkRight, exact.Rect.Left + exact.Rect.Width);
        Assert.False(exact.OverlapsSelection);

        // One pixel wider is a real overflow, and must be reported.
        var oneWider = SpritePlacement.Place(
            selectionLeft: 100,
            selectionTop: 200,
            selectionWidth: 300,
            selectionHeight: 70,
            spriteWidthPx: 1514,
            spriteHeightPx: 1080,
            gapPx: 7,
            WorkLeft,
            WorkTop,
            WorkRight,
            WorkBottom);

        Assert.True(oneWider.Shrunk);
        Assert.Equal(1513, oneWider.Rect.Width);
    }
}
