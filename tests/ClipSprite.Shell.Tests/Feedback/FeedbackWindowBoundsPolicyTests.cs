using ClipSprite.Platform.Windows.Overlay;
using ClipSprite.Shell.Feedback;
using Xunit;

namespace ClipSprite.Shell.Tests.Feedback;

/// <summary>
/// Task M2-4F S1: the overlay must never cover the taskbar row or leave the
/// monitor's work area, and must degrade to sprite-only when too little of it
/// would survive.
/// </summary>
public sealed class FeedbackWindowBoundsPolicyTests
{
    // A maximized window on the owner's 1920x1080 primary monitor:
    // frame (-8,-8,1928,1040), halo pad 82 -> requested (-90,-90,2108,1212),
    // work area (0,0,1920,1032) (taskbar occupies the bottom 48 px).
    private static readonly PhysicalRect WorkArea = new(0, 0, 1920, 1032);
    private static readonly PhysicalRect MaximizedOverlay = new(-90, -90, 2108, 1212);

    [Fact]
    public void ClampsToWorkAreaBottom()
    {
        var result = FeedbackWindowBoundsPolicy.Clamp(MaximizedOverlay, WorkArea);

        Assert.False(result.IsClampedAway);
        Assert.Equal(WorkArea.Bottom, result.Bounds.Bottom);
        Assert.True(result.Bounds.Bottom <= WorkArea.Bottom);
    }

    [Fact]
    public void NeverCoversTaskbarRow()
    {
        // A request that extends well below the taskbar.
        var requested = new PhysicalRect(0, 0, 1920, 1200);
        var result = FeedbackWindowBoundsPolicy.Clamp(requested, WorkArea);

        Assert.False(result.IsClampedAway);
        Assert.True(
            result.Bounds.Bottom <= WorkArea.Bottom,
            "clamped bottom " + result.Bounds.Bottom + " must not reach work-area bottom " + WorkArea.Bottom);
        Assert.False(FeedbackWindowBoundsPolicy.Intersects(result.Bounds, new PhysicalRect(0, WorkArea.Bottom, 1920, 48)));
    }

    [Fact]
    public void KeepsSelectionInsideWorkArea()
    {
        // A small selection rectangle already inside the work area is unchanged.
        var selection = new PhysicalRect(300, 200, 240, 360);
        var result = FeedbackWindowBoundsPolicy.Clamp(selection, WorkArea);

        Assert.False(result.IsClampedAway);
        Assert.Equal(selection, result.Bounds);
        Assert.True(FeedbackWindowBoundsPolicy.IsWithin(result.Bounds, WorkArea));
    }

    [Fact]
    public void HandlesEmptyWorkArea()
    {
        var result = FeedbackWindowBoundsPolicy.Clamp(new PhysicalRect(0, 0, 100, 100), default);

        Assert.True(result.IsClampedAway);
        Assert.True(result.Bounds.IsEmpty);
    }

    [Fact]
    public void ClampsMonitorCrossing()
    {
        // A request spanning two monitors (primary at x=0, secondary at x=1920)
        // is clipped to the work area of the monitor that owns the copy.
        var crossing = new PhysicalRect(1500, 100, 1200, 800);
        var result = FeedbackWindowBoundsPolicy.Clamp(crossing, WorkArea);

        Assert.False(result.IsClampedAway);
        Assert.True(FeedbackWindowBoundsPolicy.IsWithin(result.Bounds, WorkArea));
        Assert.Equal(WorkArea.Right, result.Bounds.Right);
    }

    [Fact]
    public void FallsBackToSpriteOnlyWhenClampedAway()
    {
        // Only a sliver overlaps: 100x100 requested, 20x20 survives = 4% < 25%.
        var workArea = new PhysicalRect(0, 0, 20, 20);
        var requested = new PhysicalRect(-80, -80, 100, 100);
        var result = FeedbackWindowBoundsPolicy.Clamp(requested, workArea);

        Assert.True(result.IsClampedAway);
        Assert.True(result.Bounds.IsEmpty);
    }
}
