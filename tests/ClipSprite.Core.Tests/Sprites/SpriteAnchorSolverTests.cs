using ClipSprite.Core.Sprites;
using Xunit;

namespace ClipSprite.Core.Tests.Sprites;

/// <summary>
/// Pins the sprite's placement rules (task book §2.3, §5, and M2-4J F-8): fully
/// outside the anchor, gap measured edge to edge, and - since M2-4J - one
/// direction that never changes. When the wanted gap does not fit it is
/// shortened, down to zero; the sprite stays on the side the user picked.
/// </summary>
public sealed class SpriteAnchorSolverTests
{
    private static readonly ScreenRect Screen = new(0, 0, 1920, 1080);

    private static SpriteAnchorRect Selection(int left, int top, int width, int height) =>
        new(left, top, width, height);

    [Fact]
    public void DownPutsTheSpriteBelowWithTheGapAndCentresItHorizontally()
    {
        var result = SpriteAnchorSolver.Solve(SpriteDirection.Down, 64, 76, 12, Selection(100, 100, 200, 30), Screen);

        Assert.Equal(SpriteDirection.Down, result.UsedDirection);
        Assert.True(result.PreferredHonored);
        Assert.False(result.Clamped);
        Assert.False(result.OverlapsAnchor);

        // 100 + 30 + 12 = 142 for the top; 100 + (200 - 64) / 2 = 168 for the left.
        Assert.Equal(new SpriteBox(168, 142, 64, 76), result.Box);
    }

    [Fact]
    public void UpPutsTheSpriteAboveTheAnchor()
    {
        var result = SpriteAnchorSolver.Solve(SpriteDirection.Up, 64, 76, 12, Selection(100, 400, 200, 30), Screen);

        Assert.Equal(SpriteDirection.Up, result.UsedDirection);
        Assert.Equal(new SpriteBox(168, 400 - 12 - 76, 64, 76), result.Box);
    }

    [Fact]
    public void LeftPutsTheSpriteLeftAndCentresItVertically()
    {
        var result = SpriteAnchorSolver.Solve(SpriteDirection.Left, 64, 76, 12, Selection(500, 100, 200, 60), Screen);

        Assert.Equal(SpriteDirection.Left, result.UsedDirection);
        // 500 - 12 - 64 = 424; 100 + (60 - 76) / 2 = 100 - 8 = 92.
        Assert.Equal(new SpriteBox(424, 92, 64, 76), result.Box);
    }

    [Fact]
    public void RightPutsTheSpriteRightAndCentresItVertically()
    {
        var result = SpriteAnchorSolver.Solve(SpriteDirection.Right, 64, 76, 12, Selection(500, 100, 200, 60), Screen);

        Assert.Equal(SpriteDirection.Right, result.UsedDirection);
        Assert.Equal(new SpriteBox(500 + 200 + 12, 92, 64, 76), result.Box);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(37)]
    public void TheGapIsExactlyTheDistanceBetweenTheEdges(int gap)
    {
        var anchor = Selection(400, 300, 180, 40);
        foreach (var direction in SpriteAnchorSolver.Order)
        {
            var box = SpriteAnchorSolver.Place(anchor, 50, 60, gap, direction);

            var measured = direction switch
            {
                SpriteDirection.Down => box.Top - anchor.Bottom,
                SpriteDirection.Up => anchor.Top - box.Bottom,
                SpriteDirection.Left => anchor.Left - box.Right,
                _ => box.Left - anchor.Right,
            };

            Assert.Equal(gap, measured);
        }
    }

    [Theory]
    [InlineData(-30, 0)]
    [InlineData(41, 41)]
    [InlineData(200, 200)]
    [InlineData(4000, SpriteAnchorSolver.MaxGapPx)]
    public void TheGapIsClampedToTheSettingsRange(int gap, int expected)
    {
        var result = SpriteAnchorSolver.Solve(SpriteDirection.Down, 50, 60, gap, Selection(400, 300, 180, 40), Screen);

        Assert.Equal(expected, result.Box.Top - (300 + 40));
        Assert.Equal(expected, result.EffectiveGapPx);
    }

    // ------------------------------------------------------------ F-8

    /// <summary>
    /// F-8 criterion: over 4 directions x gaps {0, 10, 50, 100} x sizes
    /// {32, 80, 160} - 48 combinations - the used direction is the preferred
    /// one, every time.
    /// </summary>
    [Theory]
    [MemberData(nameof(EveryCombination))]
    public void AnyGap_keepsThePreferredDirection(SpriteDirection direction, int gap, int size)
    {
        var anchor = Selection(700, 455, 400, 90);
        var result = SpriteAnchorSolver.Solve(direction, size, size, gap, anchor, Screen);

        Assert.Equal(direction, result.UsedDirection);
        Assert.False(result.Box.IsEmpty);
    }

    public static TheoryData<SpriteDirection, int, int> EveryCombination()
    {
        var data = new TheoryData<SpriteDirection, int, int>();
        foreach (var direction in new[]
                 {
                     SpriteDirection.Down, SpriteDirection.Up, SpriteDirection.Left, SpriteDirection.Right,
                 })
        {
            foreach (var gap in new[] { 0, 10, 50, 100 })
            {
                foreach (var size in new[] { 32, 80, 160 })
                {
                    data.Add(direction, gap, size);
                }
            }
        }

        return data;
    }

    [Fact]
    public void OversizedGap_isCompressed_notRedirected()
    {
        // An anchor 100 px above the bottom, a 200 px sprite, a 100 px gap: the
        // gap cannot fit, and the old solver flipped the sprite to "up". Now the
        // direction stays "down" and the gap shrinks to what the screen leaves.
        var anchor = Selection(100, 880, 200, 20);
        var result = SpriteAnchorSolver.Solve(SpriteDirection.Down, 64, 200, 100, anchor, Screen);

        Assert.Equal(SpriteDirection.Down, result.UsedDirection);
        Assert.True(result.GapCompressed);
        Assert.True(result.Clamped);
        Assert.False(result.PreferredHonored);

        // 1080 - 900 = 180 px of room, minus the 200 px sprite, is negative, so
        // the gap is zero and the box is clamped to the screen's bottom edge.
        Assert.Equal(0, result.EffectiveGapPx);
        Assert.Equal(Screen.Bottom, result.Box.Bottom);
        Assert.Equal(Screen.Bottom - 200, result.Box.Top);
    }

    [Fact]
    public void AGapThatFitsIsNotReportedAsCompressed()
    {
        var result = SpriteAnchorSolver.Solve(SpriteDirection.Down, 64, 76, 12, Selection(100, 100, 200, 30), Screen);

        Assert.False(result.GapCompressed);
        Assert.Equal(12, result.EffectiveGapPx);
    }

    [Fact]
    public void SpriteLargerThanWorkArea_staysOnTheSameSide()
    {
        // A 60 x 60 screen cannot hold a 64 px sprite anywhere; the sprite is
        // clamped into the screen and therefore overlaps the anchor - but it is
        // still on the side the user picked, never flipped to another edge.
        var tiny = new ScreenRect(0, 0, 60, 60);
        var anchor = Selection(0, 0, 60, 60);

        var result = SpriteAnchorSolver.Solve(SpriteDirection.Down, 64, 76, 12, anchor, tiny);

        Assert.Equal(SpriteDirection.Down, result.UsedDirection);
        Assert.True(result.Clamped);
        Assert.Equal(0, result.EffectiveGapPx);

        // Clamped into the screen: the box never leaves it.
        Assert.True(tiny.Contains(result.Box) || result.Box.Width > tiny.Width,
            result.Box.ToString());
        Assert.True(result.Box.Left >= tiny.Left && result.Box.Top >= tiny.Top);
    }

    [Fact]
    public void EveryDirectionKeepsItsSideOverAFullSweep()
    {
        for (var x = 0; x <= 1800; x += 120)
        {
            for (var y = 0; y <= 1000; y += 100)
            {
                var anchor = Selection(x, y, 90, 24);
                foreach (var direction in SpriteAnchorSolver.Order)
                {
                    var result = SpriteAnchorSolver.Solve(direction, 64, 76, 12, anchor, Screen);

                    Assert.Equal(direction, result.UsedDirection);

                    // The side is only realisable when the sprite fits at zero
                    // gap; where it cannot, the clamp wins and the direction
                    // field still records the user's choice.
                    if (!result.OverlapsAnchor)
                    {
                        Assert.False(result.Box.Intersects(anchor), $"{direction} at {x},{y}");
                    }
                }
            }
        }
    }

    [Fact]
    public void TheResultStaysInsideTheScreenOrIsClampedIntoIt()
    {
        var anchor = Selection(1880, 1000, 30, 20);
        var result = SpriteAnchorSolver.Solve(SpriteDirection.Right, 100, 100, 12, anchor, Screen);

        Assert.Equal(SpriteDirection.Right, result.UsedDirection);
        Assert.True(
            Screen.Contains(result.Box) || result.OverlapsAnchor,
            result.Box.ToString());
        Assert.True(result.Box.Left >= Screen.Left && result.Box.Right <= Screen.Right);
    }

    [Fact]
    public void AnAnchorWhollyOffScreenStillProducesInsideTheScreenOrClamped()
    {
        var anchor = Selection(-5000, -5000, 40, 40);
        var result = SpriteAnchorSolver.Solve(SpriteDirection.Down, 64, 76, 12, anchor, Screen);

        Assert.True(result.Clamped || Screen.Contains(result.Box));
        Assert.Equal(SpriteDirection.Down, result.UsedDirection);
    }

    [Fact]
    public void NegativeCoordinatesStayNegativeInsteadOfWrapping()
    {
        var screen = new ScreenRect(-3840, -200, 3840, 1080);
        var result = SpriteAnchorSolver.Solve(SpriteDirection.Left, 48, 48, 8, Selection(-2000, -100, 100, 20), screen);

        Assert.Equal(SpriteDirection.Left, result.UsedDirection);
        Assert.Equal(-2000 - 8 - 48, result.Box.Left);
        Assert.True(result.Box.Left < 0);
    }

    [Fact]
    public void ZeroAndNegativeSpriteSizesReadAsOnePixel()
    {
        var result = SpriteAnchorSolver.Solve(SpriteDirection.Down, 0, -5, 12, Selection(100, 100, 100, 20), Screen);

        Assert.Equal(1, result.Box.Width);
        Assert.Equal(1, result.Box.Height);
    }

    [Fact]
    public void TouchingTheAnchorEdgeWithZeroGapIsNotAnOverlap()
    {
        var anchor = Selection(100, 100, 100, 20);
        var result = SpriteAnchorSolver.Solve(SpriteDirection.Down, 40, 40, 0, anchor, Screen);

        Assert.Equal(anchor.Bottom, result.Box.Top);
        Assert.False(result.OverlapsAnchor);
        Assert.False(result.Box.Intersects(anchor));
    }

    [Fact]
    public void ASpriteWiderThanTheAnchorIsCentredNotLeftAligned()
    {
        var result = SpriteAnchorSolver.Solve(
            SpriteDirection.Down,
            200,
            40,
            12,
            Selection(1000, 500, 20, 20),
            Screen);

        // 1000 + (20 - 200) / 2 = 1000 - 90 = 910.
        Assert.Equal(910, result.Box.Left);
        Assert.Equal(910 + 100, result.Box.Left + (result.Box.Width / 2));
    }

    [Fact]
    public void TheDefaultGapAndMaximumAreTheDocumentedConstants()
    {
        Assert.Equal(12, SpriteAnchorSolver.DefaultGapPx);

        // Task M2-4J F-10 raises the gap slider ceiling from 80 to 200 px.
        Assert.Equal(200, SpriteAnchorSolver.MaxGapPx);
    }

    [Fact]
    public void TheSettingsOrderIsDownUpLeftRight()
    {
        // The order is the settings page's button order. It is no longer a
        // degradation order (F-8) - the solver never walks past the first.
        Assert.Equal(
            new[]
            {
                SpriteDirection.Down, SpriteDirection.Up, SpriteDirection.Left, SpriteDirection.Right,
            },
            SpriteAnchorSolver.Order.ToArray());
    }

    [Fact]
    public void ScreenContainsAccountsForEveryEdge()
    {
        var screen = new ScreenRect(-100, -100, 200, 200);

        Assert.True(screen.Contains(new SpriteBox(-100, -100, 200, 200)));
        Assert.False(screen.Contains(new SpriteBox(-101, -100, 200, 200)));
        Assert.False(screen.Contains(new SpriteBox(-100, -100, 201, 200)));
    }
}
