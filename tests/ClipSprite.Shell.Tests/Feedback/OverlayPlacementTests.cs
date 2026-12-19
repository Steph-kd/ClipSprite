using ClipSprite.Platform.Windows.Overlay;
using ClipSprite.Platform.Windows.Uia;
using ClipSprite.Shell.Feedback;
using Xunit;

namespace ClipSprite.Shell.Tests.Feedback;

public sealed class OverlayPlacementTests
{
    private static SelectionProbeResult Found(
        int left,
        int top,
        int width,
        int height,
        string source = "uia-textpattern") =>
        new(true, left, top, width, height, source, 1200, null);

    private static SelectionProbeResult NotFound(
        string source = "uia",
        string? reason = "no-selection") =>
        new(false, 0, 0, 0, 0, source, 900, reason);

    [Fact]
    public void DefaultHaloThicknessMatchesTheProductPlan()
    {
        Assert.Equal(24, OverlayPlacement.DefaultHaloThicknessPx);
    }

    [Fact]
    public void ASuccessfulSelectionIsInflatedByTheHalo()
    {
        var result = OverlayPlacement.FromSelection(Found(200, 300, 100, 50));

        Assert.True(result.Placed);
        Assert.Null(result.Reason);
        Assert.Equal(new PhysicalRect(176, 276, 148, 98), result.Bounds);
    }

    [Fact]
    public void TheProbeSourceIsPassedThroughRatherThanFlattened()
    {
        var textPattern = OverlayPlacement.FromSelection(Found(10, 10, 10, 10, "uia-textpattern"));
        var selectionPattern = OverlayPlacement.FromSelection(Found(10, 10, 10, 10, "uia-selectionpattern"));

        Assert.Equal("uia-textpattern", textPattern.Source);
        Assert.Equal("uia-selectionpattern", selectionPattern.Source);
    }

    [Fact]
    public void AHaloThicknessOfZeroLeavesTheTargetAlone()
    {
        var result = OverlayPlacement.FromSelection(Found(200, 300, 100, 50), haloThicknessPx: 0);

        Assert.True(result.Placed);
        Assert.Equal(new PhysicalRect(200, 300, 100, 50), result.Bounds);
    }

    [Theory]
    [InlineData(-1, 300)]
    [InlineData(200, -1)]
    [InlineData(-3840, -200)]
    public void ASelectionLeftOfTheOriginIsReportedAsUncoveredRatherThanMoved(int left, int top)
    {
        var result = OverlayPlacement.FromSelection(Found(left, top, 100, 50));

        Assert.False(result.Placed);
        Assert.Equal(OverlayPlacementSource.NegativeCoordinates, result.Source);
        Assert.Equal(OverlayPlacementReason.NegativeCoordinates, result.Reason);
        Assert.Equal(default, result.Bounds);
    }

    [Theory]
    [InlineData(0, 50)]
    [InlineData(100, 0)]
    [InlineData(-10, 50)]
    public void AnEmptyTargetIsNeverInflatedIntoAVisibleOverlay(int width, int height)
    {
        var result = OverlayPlacement.FromTarget(new PhysicalRect(300, 400, width, height), "uia");

        Assert.False(result.Placed);
        Assert.Equal("uia", result.Source);
        Assert.Equal(OverlayPlacementReason.EmptyRect, result.Reason);
    }

    [Fact]
    public void AFailedProbeKeepsTheProbesOwnSourceAndReason()
    {
        var result = OverlayPlacement.FromSelection(NotFound("uia", "uia-elevation-mismatch"));

        Assert.False(result.Placed);
        Assert.Equal("uia", result.Source);
        Assert.Equal("uia-elevation-mismatch", result.Reason);
    }

    [Fact]
    public void AFailedProbeWithNoReasonFallsBackToNoSelection()
    {
        var result = OverlayPlacement.FromSelection(NotFound(reason: null));

        Assert.False(result.Placed);
        Assert.Equal(OverlayPlacementReason.NoSelection, result.Reason);
    }

    [Fact]
    public void APointerElementIsPreferredOverTheCursorSquare()
    {
        // Task M2-4I-R1 B-7: when UIA has nothing but a pointer-anchored
        // element exists, the overlay anchors on the element - the 48x48 cursor
        // square is gone from the chain.
        var result = OverlayPlacement.Resolve(
            NotFound(),
            new PhysicalRect(640, 480, 1, 1),
            new PhysicalRect(0, 0, 1920, 1080),
            OverlayPlacement.DefaultHaloThicknessPx,
            new PhysicalRect(600, 460, 90, 30));

        Assert.True(result.Placed);
        Assert.Equal(OverlayPlacement.PointerElementSource, result.Source);
        Assert.Equal(new PhysicalRect(576, 436, 138, 78), result.Bounds);
    }

    [Fact]
    public void AnUnusablePointerElementFallsBackToSpriteOnly()
    {
        // No pointer element: the honest answer is sprite-only at the pointer
        // position (1x1 anchor, no halo), never the 48x48 cursor square.
        var result = OverlayPlacement.Resolve(
            NotFound(),
            new PhysicalRect(640, 480, 1, 1),
            new PhysicalRect(0, 0, 1920, 1080));

        Assert.True(result.Placed);
        Assert.Equal(OverlayPlacement.PointerSpriteOnlySource, result.Source);
        Assert.Equal(new PhysicalRect(616, 456, 49, 49), result.Bounds);
    }

    [Fact]
    public void AnOffScreenSelectionIsNotSilentlyDowngradedToThePointer()
    {
        var result = OverlayPlacement.Resolve(
            Found(-3840, 100, 200, 40),
            new PhysicalRect(640, 480, 1, 1),
            new PhysicalRect(0, 0, 1920, 1080));

        Assert.False(result.Placed);
        Assert.Equal(OverlayPlacementSource.NegativeCoordinates, result.Source);
    }

    [Fact]
    public void ALocatedSelectionAlwaysWinsOverThePointer()
    {
        var result = OverlayPlacement.Resolve(
            Found(100, 100, 20, 20),
            new PhysicalRect(640, 480, 1, 1),
            new PhysicalRect(0, 0, 1920, 1080));

        Assert.True(result.Placed);
        Assert.Equal("uia-textpattern", result.Source);
        Assert.Equal(new PhysicalRect(76, 76, 68, 68), result.Bounds);
    }

    [Fact]
    public void EveryFailureCarriesANonEmptyToken()
    {
        var results = new[]
        {
            OverlayPlacement.FromSelection(NotFound(reason: null)),
            OverlayPlacement.FromTarget(new PhysicalRect(1, 1, 0, 10), "uia"),
            OverlayPlacement.FromTarget(new PhysicalRect(-1, 1, 10, 10), "uia"),
            OverlayPlacement.FromForegroundWindow(default),
        };

        Assert.All(results, r => Assert.False(r.Placed));
        Assert.All(results, r => Assert.False(string.IsNullOrWhiteSpace(r.Source)));
        Assert.All(results, r => Assert.False(string.IsNullOrWhiteSpace(r.Reason)));
    }
}
