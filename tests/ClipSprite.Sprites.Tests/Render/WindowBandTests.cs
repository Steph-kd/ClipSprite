using ClipSprite.Core.Halo;
using ClipSprite.Sprites.Render;
using Xunit;

namespace ClipSprite.Sprites.Tests.Render;

/// <summary>
/// The whole-window bands: one per selected edge, lit from the frame inward and
/// faded out at both ends so a single edge does not stop on a straight cut.
/// </summary>
public sealed class WindowBandTests
{
    private const int Width = 240;
    private const int Height = 160;
    private const int Depth = 14;

    private static readonly SkiaSpriteRenderer Renderer = new();

    private static readonly PixelRect Window = new(0, 0, Width, Height);

    private static IReadOnlyList<HaloBandRect> Bands(HaloEdgeMask edges)
    {
        // Built edge by edge, exactly as FeedbackFrameComposer does it: a band
        // now runs the whole length of its edge, so its rectangle alone can no
        // longer say which edge it came from.
        var bands = new List<HaloBandRect>(4);
        foreach (var edge in new[]
                 {
                     HaloEdgeMask.Top, HaloEdgeMask.Bottom, HaloEdgeMask.Left, HaloEdgeMask.Right,
                 })
        {
            if (!HaloBandGeometry.Normalize(edges).HasFlag(edge))
            {
                continue;
            }

            foreach (var rect in HaloBandGeometry.Build(Window, edge, Depth))
            {
                bands.Add(new HaloBandRect(rect, edge));
            }
        }

        return bands;
    }

    private static OverlayFrameRequest Request(
        HaloEdgeMask edges,
        HaloStyleKind style = HaloStyleKind.Soft,
        bool withBands = true) =>
        new(
            Width,
            Height,
            new SkiaSharp.SKRectI(0, 0, Width, Height),
            new HaloOptions(
                true,
                0xFFFF7A59,
                Depth,
                HaloGeometry.DefaultCornerRadiusPx,
                1.0,
                style,
                SpreadPx: 24,
                IntensityPercent: 55),
            Sprite: null,
            new SpriteRenderOptions(48, 1.0, true),
            ElapsedMs: 0,
            HaloBands: withBands ? Bands(edges) : null,
            HaloInward: !withBands);

    private static byte Alpha(RenderResult result, int x, int y) =>
        result.BgraPremultiplied[(((y * result.Width) + x) * 4) + 3];

    /// <summary>
    /// Task M2-4J F-6: the band is dark on the frame itself and peaks a few
    /// pixels inside, so the window edge never reads as a hard ring.
    /// </summary>
    [Fact]
    public void TheTopBandRampsInFromTheBoundaryAndFadesInward()
    {
        var result = Renderer.ComposeOverlayFrame(Request(HaloEdgeMask.Top));

        var atEdge = Alpha(result, Width / 2, 0);
        var peak = Alpha(result, Width / 2, 6);
        var deeper = Alpha(result, Width / 2, 12);

        Assert.Equal(0, atEdge);
        Assert.True(peak > 60, $"band peak {peak}");
        Assert.True(deeper < peak, $"band did not fade inward: {peak} -> {deeper}");
        Assert.Equal(0, Alpha(result, Width / 2, Depth + 40));
    }

    [Fact]
    public void ARightBandStartsBrightAtTheRightBoundaryAndFadesLeft()
    {
        var result = Renderer.ComposeOverlayFrame(Request(HaloEdgeMask.Right));

        // F-6: dark on the boundary, brightest a few pixels in, gone by 40 px.
        Assert.Equal(0, Alpha(result, Width - 1, Height / 2));
        Assert.True(Alpha(result, Width - 6, Height / 2) > 60);
        Assert.True(Alpha(result, Width - 12, Height / 2) < Alpha(result, Width - 6, Height / 2));
        Assert.Equal(0, Alpha(result, Width - Depth - 40, Height / 2));
    }

    [Fact]
    public void SelectingTheTopEdgeLeavesTheOtherThreeClear()
    {
        var result = Renderer.ComposeOverlayFrame(Request(HaloEdgeMask.Top));

        Assert.Equal(0, Alpha(result, Width / 2, Height - 1));
        Assert.Equal(0, Alpha(result, 0, Height / 2));
        Assert.Equal(0, Alpha(result, Width - 1, Height / 2));
    }

    [Fact]
    public void SelectingOnlyTheLeftEdgePaintsTheLeftBandOnly()
    {
        var result = Renderer.ComposeOverlayFrame(Request(HaloEdgeMask.Left));

        Assert.True(Alpha(result, 6, Height / 2) > 60);
        Assert.Equal(0, Alpha(result, Width / 2, 0));
        Assert.Equal(0, Alpha(result, Width / 2, Height - 1));
        Assert.Equal(0, Alpha(result, Width - 1, Height / 2));
    }

    [Fact]
    public void ABandFadesOutAtBothOfItsEnds()
    {
        var result = Renderer.ComposeOverlayFrame(Request(HaloEdgeMask.Top));

        // Row 6 is inside the ramp, so the along-edge fade is measurable there
        // (row 0 is the ramp's own zero all the way across).
        var middle = Alpha(result, Width / 2, 6);
        var leftEnd = Alpha(result, 0, 6);
        var rightEnd = Alpha(result, Width - 1, 6);

        Assert.True(leftEnd < middle, $"left end {leftEnd} vs middle {middle}");
        Assert.True(rightEnd < middle, $"right end {rightEnd} vs middle {middle}");
        Assert.InRange(leftEnd, 0, 3);
        Assert.InRange(rightEnd, 0, 3);
    }

    [Fact]
    public void AllFourBandsNeverDoubleUpAtACorner()
    {
        // Every corner belongs to two bands now that each band runs the whole
        // length of its edge. The contract is max composition, not addition:
        // the all-edges frame is, pixel for pixel, the brighter of the two
        // single-edge frames - which also means the corners are no brighter
        // than the edges they join.
        var all = Renderer.ComposeOverlayFrame(Request(HaloEdgeMask.All));
        var horizontal = Renderer.ComposeOverlayFrame(Request(HaloEdgeMask.Top | HaloEdgeMask.Bottom));
        var vertical = Renderer.ComposeOverlayFrame(Request(HaloEdgeMask.Left | HaloEdgeMask.Right));

        for (var y = 0; y < Height; y++)
        {
            for (var x = 0; x < Width; x++)
            {
                Assert.Equal(
                    Math.Max(Alpha(horizontal, x, y), Alpha(vertical, x, y)),
                    Alpha(all, x, y));
            }
        }
    }

    [Fact]
    public void TheSolidStyleHoldsAFrameEdgeAndThenAFaintSkirt()
    {
        var result = Renderer.ComposeOverlayFrame(Request(HaloEdgeMask.Top, HaloStyleKind.Solid));

        Assert.True(Alpha(result, Width / 2, 0) > 120);
        Assert.InRange(Alpha(result, Width / 2, 8), 1, 40);
        Assert.Equal(0, Alpha(result, Width / 2, Depth));
    }

    [Fact]
    public void AnEmptyBandListDrawsNoBandsAtAll()
    {
        var result = Renderer.ComposeOverlayFrame(Request(HaloEdgeMask.None, withBands: false));

        // Normalize() would turn None into All, so the caller passing no bands
        // is the only way to get here; the frame must then be the inward halo of
        // the whole window, which is still not bands.
        Assert.True(Alpha(result, 0, Height / 2) > 0);
        Assert.Equal(0, Alpha(result, Width / 2, Height / 2));
    }
}
