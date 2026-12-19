using ClipSprite.Sprites.Motion;
using ClipSprite.Sprites.Render;
using SkiaSharp;
using Xunit;

namespace ClipSprite.Sprites.Tests.Render;

/// <summary>
/// Pins the animation contract of task M2-3 §2.3: the sprite leaves the anchor
/// from 18 % scale and reaches its planned box, while whichever preset the user
/// picked still starts and ends invisible.
/// </summary>
public sealed class MotionContractTests
{
    [Fact]
    public void TheSpawnScaleIsEighteenPercent()
    {
        Assert.Equal(0.18, SpriteEmergence.StartScale, 10);
        Assert.Equal(SpriteEmergence.StartScale, SkiaSpriteRenderer.EmergenceScale, 10);
    }

    [Fact]
    public void AtTimeZeroTheSpriteIsExactlyAtTheSpawnScale()
    {
        Assert.Equal(0.18, SpriteEmergence.Scale(0.0, 1.0), 10);
    }

    [Theory]
    [InlineData(0.20)]
    [InlineData(0.5)]
    [InlineData(1.0)]
    public void FromTheEnterFractionOnwardsTheSettledScaleApplies(double time)
    {
        Assert.Equal(1.0, SpriteEmergence.Scale(time, 1.0), 10);
        Assert.Equal(0.98, SpriteEmergence.Scale(time, 0.98), 10);
    }

    [Fact]
    public void TheScaleOnlyGrowsWhileEmerging()
    {
        var previous = SpriteEmergence.Scale(0, 1.0);
        for (var step = 1; step <= 40; step++)
        {
            var scale = SpriteEmergence.Scale(step / 200.0, 1.0);
            Assert.True(scale >= previous, "scale dropped at step " + step);
            previous = scale;
        }
    }

    [Fact]
    public void AnUnusableTimeStillGivesTheSpawnScale()
    {
        Assert.Equal(0.18, SpriteEmergence.Scale(double.NaN, 1.0), 10);
        Assert.Equal(0.18, SpriteEmergence.Scale(-0.4, 1.0), 10);
    }

    [Fact]
    public void ProgressIsZeroOnTheAnchorAndOneInTheBox()
    {
        Assert.Equal(0.0, SpriteEmergence.Progress(0.18), 10);
        Assert.Equal(1.0, SpriteEmergence.Progress(1.0), 10);
        Assert.Equal(0.0, SpriteEmergence.Progress(0.05), 10);   // clamped below
        Assert.Equal(1.0, SpriteEmergence.Progress(1.40), 10);   // clamped above
        Assert.Equal(0.0, SpriteEmergence.Progress(double.NaN), 10);
    }

    [Fact]
    public void HalfwayThroughTheEmergenceTheSpriteIsHalfwayOut()
    {
        var scale = SpriteEmergence.Scale(SpriteEmergence.EnterFraction / 2, 1.0);
        Assert.Equal(0.59, scale, 2);
        Assert.Equal(0.5, SpriteEmergence.Progress(scale), 2);
    }

    [Fact]
    public void EveryPresetStartsAndEndsInvisible()
    {
        foreach (var preset in MotionPresets.All)
        {
            Assert.Equal(0.0, preset.Sample(0.0).Opacity, 6);
            Assert.Equal(0.0, preset.Sample(1.0).Opacity, 6);
        }
    }

    [Fact]
    public void EveryPresetStaysInRange()
    {
        foreach (var preset in MotionPresets.All)
        {
            for (var step = 0; step <= 100; step++)
            {
                var frame = preset.Sample(step / 100.0);
                Assert.InRange(frame.Opacity, 0.0, 1.0);
                Assert.True(frame.Scale > 0, preset.Id + " produced a non-positive scale");
            }
        }
    }

    [Fact]
    public void TheDefaultPresetIsSoftFocus()
    {
        Assert.Equal("soft-focus", MotionPresets.DefaultId);
        Assert.Same(MotionPresets.SoftFocus, MotionPresets.Resolve(null));
        Assert.Same(MotionPresets.SoftFocus, MotionPresets.Resolve("not-a-preset"));
        Assert.Same(MotionPresets.PeekSettle, MotionPresets.Resolve("peek-settle"));
    }

    [Fact]
    public void ReduceMotionCollapsesTheTimelineButKeepsTheEdges()
    {
        var preset = ReduceMotionPreset.For(1200);
        Assert.Equal(0.0, preset.Sample(0.0).Opacity, 6);
        Assert.Equal(0.0, preset.Sample(1.0).Opacity, 6);
        Assert.Equal(1.0, preset.Sample(0.5).Opacity, 6);
    }

    [Fact]
    public void AFrameAtTimeZeroPlacesTheSpriteOnTheAnchorEvenWithABoxOutsideIt()
    {
        // The travel is a function of scale alone, so a window that asks for the
        // spawn scale must draw the sprite at the anchor centre and nowhere else.
        var renderer = new SkiaSpriteRenderer();
        var anchor = new SKRectI(60, 40, 180, 80);
        var box = new SKRectI(90, 92, 150, 152);
        var request = new OverlayFrameRequest(
            240,
            200,
            anchor,
            new HaloOptions(false, 0xFFFF7A59, 0, 0, 1.0),
            TestSprites.Face,
            new SpriteRenderOptions(48, 1.0, true),
            ElapsedMs: 0,
            Opacity: 1.0,
            Scale: SpriteEmergence.Scale(0.0, 1.0),
            OffsetYPx: 0.0,
            SpriteBox: box,
            MaskRect: null);

        var frame = renderer.ComposeOverlayFrame(request);
        Assert.True(Alpha(frame, anchor.MidX, anchor.MidY) > 0);
        Assert.Equal(0, Alpha(frame, box.MidX, box.MidY));
    }

    private static byte Alpha(RenderResult result, int x, int y)
        => result.BgraPremultiplied[(y * result.Width * 4) + (x * 4) + 3];
}
