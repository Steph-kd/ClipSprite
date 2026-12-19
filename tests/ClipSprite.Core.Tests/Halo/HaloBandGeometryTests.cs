using ClipSprite.Core.Halo;
using Xunit;

namespace ClipSprite.Core.Tests.Halo;

/// <summary>
/// The four window-edge bands must run the full length of their edge: the top
/// and bottom bands span the whole width, and the side bands the whole height
/// (task M2-4H H-5). The corner squares are therefore shared by two bands, and
/// <see cref="ClipSprite.Sprites.Render.HaloRaster"/> composites them with max,
/// so a corner is never twice as bright as an edge.
/// </summary>
public class HaloBandGeometryTests
{
    private static readonly PixelRect Window = new(100, 50, 800, 600);

    [Fact]
    public void AllEdgesProduceFourBandsInTopBottomLeftRightOrder()
    {
        var bands = HaloBandGeometry.Build(Window, HaloEdgeMask.All, 12);

        Assert.Equal(4, bands.Count);
        Assert.Equal(new PixelRect(100, 50, 800, 12), bands[0]);
        Assert.Equal(new PixelRect(100, 638, 800, 12), bands[1]);
        Assert.Equal(new PixelRect(100, 50, 12, 600), bands[2]);
        Assert.Equal(new PixelRect(888, 50, 12, 600), bands[3]);
    }

    [Fact]
    public void TheSideBandsRunTheWholeHeightOfTheWindow()
    {
        var bands = HaloBandGeometry.Build(Window, HaloEdgeMask.All, 12);

        foreach (var band in bands.Skip(2))
        {
            Assert.Equal(Window.Top, band.Top);
            Assert.Equal(Window.Bottom, band.Bottom);
            Assert.Equal(Window.Height, band.Height);
        }
    }

    [Fact]
    public void EachCornerIsSharedByExactlyTwoBandsAndNoMore()
    {
        const int depth = 12;
        var bands = HaloBandGeometry.Build(Window, HaloEdgeMask.All, depth);

        var corners = new[]
        {
            new PixelRect(Window.Left, Window.Top, depth, depth),
            new PixelRect(Window.Right - depth, Window.Top, depth, depth),
            new PixelRect(Window.Left, Window.Bottom - depth, depth, depth),
            new PixelRect(Window.Right - depth, Window.Bottom - depth, depth, depth),
        };

        foreach (var corner in corners)
        {
            Assert.Equal(2, bands.Count(band => !band.Intersect(corner).IsEmpty));
        }
    }

    [Fact]
    public void ASingleTopEdgeProducesOnlyTheTopBand()
    {
        var bands = HaloBandGeometry.Build(Window, HaloEdgeMask.Top, 20);

        var band = Assert.Single(bands);
        Assert.Equal(new PixelRect(100, 50, 800, 20), band);
    }

    [Fact]
    public void ASingleRightEdgeRunsTheWholeHeight()
    {
        var band = Assert.Single(HaloBandGeometry.Build(Window, HaloEdgeMask.Right, 20));

        Assert.Equal(Window.Top, band.Top);
        Assert.Equal(Window.Bottom, band.Bottom);
        Assert.Equal(Window.Right - 20, band.Left);
    }

    [Fact]
    public void BottomAndLeftBandsMeetOnlyInTheirSharedCorner()
    {
        const int depth = 10;
        var bands = HaloBandGeometry.Build(Window, HaloEdgeMask.Bottom | HaloEdgeMask.Left, depth);

        Assert.Equal(2, bands.Count);

        var overlap = bands[0].Intersect(bands[1]);
        Assert.Equal(new PixelRect(Window.Left, Window.Bottom - depth, depth, depth), overlap);
    }

    [Fact]
    public void NoEdgesNormalizesToAllEdges()
    {
        Assert.Equal(4, HaloBandGeometry.Build(Window, HaloEdgeMask.None, 12).Count);
    }

    [Fact]
    public void UnknownBitsAreIgnoredRatherThanProducingBands()
    {
        Assert.Equal(4, HaloBandGeometry.Build(Window, (HaloEdgeMask)0x40, 12).Count);
    }

    [Fact]
    public void ADepthBelowOneIsClampedToOne()
    {
        var band = Assert.Single(HaloBandGeometry.Build(Window, HaloEdgeMask.Top, 0));

        Assert.Equal(1, band.Height);
    }

    [Fact]
    public void ADepthAboveHalfOfTheShorterSideIsClamped()
    {
        // Task M2-4K: half, the prototype's own cap, instead of a quarter.
        var window = new PixelRect(0, 0, 200, 80);
        var bands = HaloBandGeometry.Build(window, HaloEdgeMask.All, 999);

        Assert.Equal(40, bands[0].Height);
        Assert.Equal(40, bands[2].Width);
        Assert.Equal(80, bands[2].Height);
    }

    [Fact]
    public void AZeroSizedWindowProducesNoBands()
    {
        Assert.Empty(HaloBandGeometry.Build(new PixelRect(10, 10, 0, 0), HaloEdgeMask.All, 12));
    }

    [Fact]
    public void TheBandAreasAddUpToThePerimeterTimesTheDepth()
    {
        const int depth = 12;
        var bands = HaloBandGeometry.Build(Window, HaloEdgeMask.All, depth);

        // Two horizontal bands of the full width, two vertical of the full
        // height; the corner squares are counted twice on purpose, because they
        // are drawn twice and composited with max.
        var expected = (2 * Window.Width * depth) + (2 * Window.Height * depth);
        Assert.Equal(expected, bands.Sum(band => band.Area));
    }

    [Fact]
    public void AWideButShortWindowStillProducesValidSideBands()
    {
        var window = new PixelRect(-40, 20, 400, 81);
        var bands = HaloBandGeometry.Build(window, HaloEdgeMask.All, 20);

        Assert.Equal(4, bands.Count);
        Assert.All(bands, band => Assert.True(band.Width > 0 && band.Height > 0));
    }
}