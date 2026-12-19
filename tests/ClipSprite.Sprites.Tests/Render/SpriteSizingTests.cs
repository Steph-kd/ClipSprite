using ClipSprite.Sprites.Render;
using Xunit;

namespace ClipSprite.Sprites.Tests.Render;

public sealed class SpriteSizingTests
{
    [Fact]
    public void FitToHeight_WideSource_KeepsItsAspectRatio()
    {
        var size = SpriteSizing.FitToHeight(sourceWidth: 200, sourceHeight: 100, targetHeightPx: 50);

        Assert.Equal(100, size.Width);
        Assert.Equal(50, size.Height);
    }

    [Fact]
    public void FitToHeight_TallSource_KeepsItsAspectRatio()
    {
        var size = SpriteSizing.FitToHeight(sourceWidth: 100, sourceHeight: 200, targetHeightPx: 50);

        Assert.Equal(25, size.Width);
        Assert.Equal(50, size.Height);
    }

    [Fact]
    public void FitToHeight_SquareSource_StaysSquare()
    {
        var size = SpriteSizing.FitToHeight(sourceWidth: 64, sourceHeight: 64, targetHeightPx: 48);

        Assert.Equal(48, size.Width);
        Assert.Equal(48, size.Height);
    }

    [Fact]
    public void FitToHeight_WithoutPreservingAspect_MakesASquare()
    {
        var size = SpriteSizing.FitToHeight(
            sourceWidth: 200,
            sourceHeight: 100,
            targetHeightPx: 50,
            preserveAspectRatio: false);

        Assert.Equal(50, size.Width);
        Assert.Equal(50, size.Height);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(0, 100)]
    [InlineData(-8, 64)]
    public void FitToHeight_SourceWithNoUsableSize_FallsBackToASquare(int sourceWidth, int sourceHeight)
    {
        var size = SpriteSizing.FitToHeight(sourceWidth, sourceHeight, targetHeightPx: 40);

        Assert.Equal(40, size.Width);
        Assert.Equal(40, size.Height);
    }

    [Fact]
    public void FitToHeight_RoundsHalvesAwayFromZero()
    {
        // 3 x (5 / 2) = 7.5, which rounds to 8 rather than to the even number.
        var size = SpriteSizing.FitToHeight(sourceWidth: 3, sourceHeight: 2, targetHeightPx: 5);

        Assert.Equal(8, size.Width);
        Assert.Equal(5, size.Height);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(-100, 1)]
    [InlineData(99_999, 4096)]
    public void FitToHeight_ClampsTheTargetHeight(int requested, int expected)
    {
        var size = SpriteSizing.FitToHeight(sourceWidth: 10, sourceHeight: 10, targetHeightPx: requested);

        Assert.Equal(expected, size.Height);
        Assert.Equal(expected, size.Width);
    }
}
