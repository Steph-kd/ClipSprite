using ClipSprite.Shell.Popup;
using Xunit;

namespace ClipSprite.Shell.Tests.Popup;

/// <summary>
/// Pins where the history popup opens (task M2-3 §2.6 R6 / U6).
/// </summary>
/// <remarks>
/// The defect was two-fold: the popup ignored any saved position and re-derived
/// its spot from the cursor on every open, and it could be moved only by
/// reopening it. These tests cover the rule that the dragged position wins, the
/// cursor rule still applies on first open, and neither can leave the popup
/// off screen.
/// </remarks>
public sealed class PopupPlacementTests
{
    private static readonly PopupArea Work = new(0, 0, 1920, 1040);

    private const int Width = 440;
    private const int Height = 640;

    [Fact]
    public void FirstOpen_sits_above_and_left_of_the_cursor()
    {
        var placement = PopupPlacementSolver.Solve(
            PopupSavedPosition.None,
            Work,
            Width,
            Height,
            new PopupPoint(1800, 1000));

        Assert.False(placement.FromSavedPosition);
        Assert.False(placement.Clamped);
        Assert.Equal(1800 - Width + PopupPlacementSolver.CursorOffsetX, placement.Left);
        Assert.Equal(1000 - Height - PopupPlacementSolver.CursorOffsetY, placement.Top);
    }

    [Fact]
    public void ADraggedPosition_wins_over_the_cursor()
    {
        var saved = new PopupSavedPosition(true, 300, 200);

        var placement = PopupPlacementSolver.Solve(saved, Work, Width, Height, new PopupPoint(1900, 1030));

        Assert.True(placement.FromSavedPosition);
        Assert.False(placement.Clamped);
        Assert.Equal(300, placement.Left);
        Assert.Equal(200, placement.Top);
    }

    [Fact]
    public void ADraggedPosition_is_reused_even_on_a_different_monitor()
    {
        var saved = new PopupSavedPosition(true, -1200, 40); // a monitor left of the primary one
        var wide = new PopupArea(-1920, 0, 3840, 1080);

        var placement = PopupPlacementSolver.Solve(saved, wide, Width, Height, new PopupPoint(10, 10));

        Assert.Equal(-1200, placement.Left);
        Assert.Equal(40, placement.Top);
        Assert.False(placement.Clamped);
    }

    [Fact]
    public void ASavedPosition_offScreen_is_pulled_back_with_the_edge_margin()
    {
        var saved = new PopupSavedPosition(true, 5000, 5000);

        var placement = PopupPlacementSolver.Solve(saved, Work, Width, Height, new PopupPoint(500, 500));

        Assert.True(placement.FromSavedPosition);
        Assert.True(placement.Clamped);
        Assert.Equal(Work.Right - Width - PopupPlacementSolver.EdgeMarginPx, placement.Left);
        Assert.Equal(Work.Bottom - Height - PopupPlacementSolver.EdgeMarginPx, placement.Top);
    }

    [Fact]
    public void ANegativeSavedPosition_is_pulled_back_too()
    {
        var saved = new PopupSavedPosition(true, -300, -120);

        var placement = PopupPlacementSolver.Solve(saved, Work, Width, Height, new PopupPoint(500, 500));

        Assert.True(placement.Clamped);
        Assert.Equal(Work.Left + PopupPlacementSolver.EdgeMarginPx, placement.Left);
        Assert.Equal(Work.Top + PopupPlacementSolver.EdgeMarginPx, placement.Top);
    }

    [Fact]
    public void TheCursorRule_is_clamped_at_the_top_left_corner()
    {
        var placement = PopupPlacementSolver.Solve(PopupSavedPosition.None, Work, Width, Height, new PopupPoint(0, 0));

        Assert.True(placement.Clamped);
        Assert.Equal(PopupPlacementSolver.EdgeMarginPx, placement.Left);
        Assert.Equal(PopupPlacementSolver.EdgeMarginPx, placement.Top);
    }

    [Fact]
    public void ThePopupIs_always_inside_the_work_area()
    {
        var cursors = new[]
        {
            new PopupPoint(0, 0),
            new PopupPoint(1919, 1039),
            new PopupPoint(960, 520),
            new PopupPoint(-50, -50),
        };

        foreach (var cursor in cursors)
        {
            foreach (var saved in new[] { PopupSavedPosition.None, new PopupSavedPosition(true, 1919, 1039) })
            {
                var placement = PopupPlacementSolver.Solve(saved, Work, Width, Height, cursor);

                Assert.InRange(placement.Left, Work.Left + PopupPlacementSolver.EdgeMarginPx, Work.Right - Width - PopupPlacementSolver.EdgeMarginPx);
                Assert.InRange(placement.Top, Work.Top + PopupPlacementSolver.EdgeMarginPx, Work.Bottom - Height - PopupPlacementSolver.EdgeMarginPx);
            }
        }
    }

    [Fact]
    public void AWorkArea_smaller_than_the_popup_still_gives_the_top_left_corner()
    {
        var tiny = new PopupArea(0, 0, 300, 300);

        var placement = PopupPlacementSolver.Solve(PopupSavedPosition.None, tiny, Width, Height, new PopupPoint(250, 250));

        Assert.True(placement.Clamped);
        Assert.Equal(0, placement.Left);
        Assert.Equal(0, placement.Top);
    }

    [Fact]
    public void AClampedSavedPosition_is_still_reported_as_saved()
    {
        // The distinction matters to the shell: a clamped saved position must not
        // silently fall back to the cursor rule on the next open.
        var placement = PopupPlacementSolver.Solve(
            new PopupSavedPosition(true, 9000, -9000), Work, Width, Height, new PopupPoint(100, 100));

        Assert.True(placement.FromSavedPosition);
        Assert.True(placement.Clamped);
    }

    [Fact]
    public void Reopening_with_the_same_inputs_gives_the_same_spot()
    {
        // "It jumps around" was the complaint: two opens with the cursor in the
        // same place must land in the same place.
        var cursor = new PopupPoint(1700, 1000);

        var first = PopupPlacementSolver.Solve(PopupSavedPosition.None, Work, Width, Height, cursor);
        var second = PopupPlacementSolver.Solve(PopupSavedPosition.None, Work, Width, Height, cursor);

        Assert.Equal(first, second);
    }
}
