// Task M2-4J F-7: the settings sample draws at 1:1 real pixels, so this map is
// no longer used by the product. The type is kept (with its history) and so are
// its tests, which still pin the arithmetic it documents.
#pragma warning disable CS0618

using ClipSprite.Core.Sprites;
using Xunit;

namespace ClipSprite.Core.Tests.Sprites;

/// <summary>
/// Task M2-4I J-4: the settings sample is a 0.2-scale picture of a
/// 1800×1000 desktop, and solving on the sample answers the same directions as
/// solving on the world.
/// </summary>
public sealed class PreviewScaleMapTests
{
    /// <summary>The sprite page's fake selection, in world pixels: the sample's
    /// 80×18 DIP segment stands for a 400×90 px selection.</summary>
    private static readonly SpriteAnchorRect WorldSelection = new(700, 455, 400, 90);

    private static readonly ScreenRect WorldScreen = new(0, 0, PreviewScaleMap.WorldWidthPx, PreviewScaleMap.WorldHeightPx);

    private static readonly ScreenRect PreviewScreen = new(0, 0, PreviewScaleMap.PreviewWidthPx, PreviewScaleMap.PreviewHeightPx);

    [Fact]
    public void Preview_scale_maps_world_to_canvas()
    {
        Assert.Equal(0.2, PreviewScaleMap.Scale);
        Assert.Equal(360, PreviewScaleMap.ToPreviewPx(PreviewScaleMap.WorldWidthPx));
        Assert.Equal(200, PreviewScaleMap.ToPreviewPx(PreviewScaleMap.WorldHeightPx));
        Assert.Equal(80, PreviewScaleMap.ToPreviewPx(400));
        Assert.Equal(16, PreviewScaleMap.ToPreviewPx(80));
        Assert.Equal(new SpriteAnchorRect(140, 91, 80, 18), PreviewScaleMap.ScaleAnchor(WorldSelection));
    }

    [Theory]
    [InlineData(SpriteDirection.Down, 64)]
    [InlineData(SpriteDirection.Down, 182)]
    [InlineData(SpriteDirection.Down, 400)]
    [InlineData(SpriteDirection.Up, 64)]
    [InlineData(SpriteDirection.Up, 182)]
    [InlineData(SpriteDirection.Up, 400)]
    [InlineData(SpriteDirection.Left, 64)]
    [InlineData(SpriteDirection.Left, 182)]
    [InlineData(SpriteDirection.Left, 400)]
    [InlineData(SpriteDirection.Right, 64)]
    [InlineData(SpriteDirection.Right, 182)]
    [InlineData(SpriteDirection.Right, 400)]
    public void Preview_direction_matches_the_world_solver(SpriteDirection preferred, int worldSize)
    {
        // The 80 px world gap is the widest the settings offer, so the large
        // sizes actually exercise the degradation order rather than always
        // fitting in the preferred direction.
        const int worldGap = 80;

        var world = SpriteAnchorSolver.Solve(
            preferred,
            worldSize,
            worldSize,
            worldGap,
            WorldSelection,
            WorldScreen,
            visualInset: true);

        var previewSize = PreviewScaleMap.ToPreviewPx(worldSize);
        var previewGap = PreviewScaleMap.ToPreviewPx(worldGap);
        var preview = SpriteAnchorSolver.Solve(
            preferred,
            previewSize,
            previewSize,
            previewGap,
            PreviewScaleMap.ScaleAnchor(WorldSelection),
            PreviewScreen,
            visualInset: true);

        Assert.Equal(world.UsedDirection, preview.UsedDirection);
        Assert.Equal(world.Clamped, preview.Clamped);
    }

    [Fact]
    public void ClampOutside_keeps_the_gap_when_there_is_room()
    {
        // Task M2-4J F-8: a 159 px sprite above an anchor with only 91 px of
        // headroom cannot fit, so the gap is shortened to zero and the box is
        // clamped into the screen. The old clamp let the box step past the
        // anchor (top = 91 - 12 - 159 = -80); the direction still never
        // changes, which is the property this test cares about.
        var result = SpriteAnchorSolver.Solve(
            SpriteDirection.Up,
            159,
            159,
            gapPx: 12,
            new SpriteAnchorRect(140, 91, 80, 18),
            PreviewScreen);

        Assert.True(result.Clamped);
        Assert.Equal(0, result.EffectiveGapPx);
        Assert.Equal(SpriteDirection.Up, result.UsedDirection);
        Assert.Equal(PreviewScreen.Top, result.Box.Top);
        Assert.True(result.OverlapsAnchor, "with no room the clamp wins over staying clear");
    }

    [Fact]
    public void ScaleAnchor_keeps_the_sample_selection_centred()
    {
        // The mapped selection's centre must sit at the sample's centre within
        // one DIP, in both axes - that is what makes the sample read as "the
        // same desktop, one fifth size".
        var mapped = PreviewScaleMap.ScaleAnchor(WorldSelection);
        var centreX = mapped.Left + (mapped.Width / 2.0);
        var centreY = mapped.Top + (mapped.Height / 2.0);

        Assert.InRange(centreX, PreviewScaleMap.PreviewWidthPx / 2.0 - 1, PreviewScaleMap.PreviewWidthPx / 2.0 + 1);
        Assert.InRange(centreY, PreviewScaleMap.PreviewHeightPx / 2.0 - 1, PreviewScaleMap.PreviewHeightPx / 2.0 + 1);
    }

    [Theory]
    [InlineData(24, 5)]
    [InlineData(76, 15)]
    [InlineData(400, 80)]
    public void ToPreviewPx_maps_every_sprite_size_into_the_canvas(int worldSize, int expectedPreviewSize)
    {
        var mapped = PreviewScaleMap.ToPreviewPx(worldSize);

        Assert.Equal(expectedPreviewSize, mapped);
        Assert.InRange(mapped, 1, PreviewScaleMap.PreviewHeightPx);
    }
}
