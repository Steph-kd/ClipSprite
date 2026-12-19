using ClipSprite.Core.Halo;
using Xunit;

namespace ClipSprite.Core.Tests.Halo;

/// <summary>
/// Task M2-4F: exact-geometry invariants of the window bands used by S1/S5.
/// Each case asserts a real contract (exact rect / band count / clamping), not
/// a restatement of the implementation.
/// </summary>
public sealed class HaloBandGeometryExactTests
{
    // 100x40 window at (10,20): max depth = min(100,40)/2 = 20 (task M2-4K).
    private static readonly PixelRect Window = new(10, 20, 100, 40);

    [Theory]
    [InlineData(HaloEdgeMask.Top, 10, 20, 100, 10)]
    [InlineData(HaloEdgeMask.Bottom, 10, 50, 100, 10)]
    [InlineData(HaloEdgeMask.Left, 10, 20, 10, 40)]
    [InlineData(HaloEdgeMask.Right, 100, 20, 10, 40)]
    public void SingleEdgeProducesExactlyThatBand(HaloEdgeMask edge, int x, int y, int w, int h)
    {
        var band = Assert.Single(HaloBandGeometry.Build(Window, edge, 10));
        Assert.Equal(x, band.Left);
        Assert.Equal(y, band.Top);
        Assert.Equal(w, band.Width);
        Assert.Equal(h, band.Height);
    }

    [Theory]
    [InlineData(HaloEdgeMask.All, 4)]
    [InlineData(HaloEdgeMask.Top | HaloEdgeMask.Bottom, 2)]
    [InlineData(HaloEdgeMask.Left | HaloEdgeMask.Right, 2)]
    [InlineData(HaloEdgeMask.Top | HaloEdgeMask.Left, 2)]
    [InlineData(HaloEdgeMask.Top, 1)]
    [InlineData(HaloEdgeMask.Bottom, 1)]
    [InlineData(HaloEdgeMask.Left, 1)]
    [InlineData(HaloEdgeMask.Right, 1)]
    [InlineData(HaloEdgeMask.Top | HaloEdgeMask.Bottom | HaloEdgeMask.Left, 3)]
    public void MaskProducesExpectedBandCount(HaloEdgeMask mask, int expected)
    {
        Assert.Equal(expected, HaloBandGeometry.Build(Window, mask, 10).Count);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(4, 4)]
    [InlineData(10, 10)]
    [InlineData(11, 11)]
    [InlineData(20, 20)]
    [InlineData(40, 20)]
    public void DepthIsClampedToHalfOfShorterSide(int requested, int expectedDepth)
    {
        var top = HaloBandGeometry.Build(Window, HaloEdgeMask.Top, requested).Single();
        Assert.Equal(expectedDepth, top.Height);
    }

    [Theory]
    [InlineData(1, 40)]   // width below 2
    [InlineData(40, 1)]   // height below 2
    [InlineData(1, 1)]
    public void WindowTooSmallForABandProducesNone(int width, int height)
    {
        Assert.Empty(HaloBandGeometry.Build(new PixelRect(0, 0, width, height), HaloEdgeMask.All, 4));
    }

    [Theory]
    [InlineData(HaloEdgeMask.Top)]
    [InlineData(HaloEdgeMask.Bottom)]
    [InlineData(HaloEdgeMask.Left)]
    [InlineData(HaloEdgeMask.Right)]
    public void EachSingleBandAreaIsDepthTimesSpan(HaloEdgeMask edge)
    {
        var band = HaloBandGeometry.Build(Window, edge, 10).Single();
        // Task M2-4H H-5: every band runs the full length of its edge.
        var span = edge is HaloEdgeMask.Top or HaloEdgeMask.Bottom ? Window.Width : Window.Height;
        Assert.Equal(10 * span, band.Area);
    }

    [Theory]
    [InlineData("ALL")]
    [InlineData(" all ")]
    [InlineData("all,top")]
    public void EdgeTextNormalisesToAllForFullMasks(string text)
    {
        Assert.Equal(HaloEdgeMask.All, HaloEdgeText.Parse(text));
    }

    [Fact]
    public void DuplicateTokensCollapseToTheSingleEdge()
    {
        Assert.Equal(HaloEdgeMask.Top, HaloEdgeText.Parse("top,top"));
    }

    [Theory]
    [InlineData(HaloEdgeMask.Top, "top")]
    [InlineData(HaloEdgeMask.Bottom, "bottom")]
    [InlineData(HaloEdgeMask.Left, "left")]
    [InlineData(HaloEdgeMask.Right, "right")]
    public void EdgeTextFormatsSingleEdgeCanonically(HaloEdgeMask mask, string expected)
    {
        Assert.Equal(expected, HaloEdgeText.Format(mask));
    }
}
