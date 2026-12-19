using ClipSprite.Sprites;
using ClipSprite.Sprites.Render;
using SkiaSharp;
using Xunit;

namespace ClipSprite.Sprites.Tests.Render;

/// <summary>
/// Pins the anchor erase (task M2-3 §2.3): however the sprite animates, the
/// pixels over the selected text are fully transparent, so the user never sees
/// the sprite painted on top of the text it was copied from (U2).
/// </summary>
/// <remarks>
/// The animation starts at <c>scale = 0.18</c> with the sprite shrunk to the
/// anchor's centre, which is exactly the case where a naive renderer leaves the
/// sprite sitting on the text. The mask is therefore asserted at three points of
/// the animation, not just at the end, and every pixel inside the anchor is
/// checked rather than a single sample.
/// </remarks>
public sealed class SpriteMaskTests
{
    private const int Width = 240;
    private const int Height = 200;
    private const double EmergenceScale = 0.18;

    /// <summary>The anchor, inset from the window by the halo padding.</summary>
    private static SKRectI Anchor => new(60, 40, 180, 80);

    /// <summary>The sprite box: fully below the anchor with a 12 px gap.</summary>
    private static SKRectI SpriteBox => new(90, 92, 150, 152);

    private static readonly SkiaSpriteRenderer Renderer = new();

    private static OverlayFrameRequest Request(double scale, SKRectI? mask) =>
        new(
            Width,
            Height,
            Anchor,
            new HaloOptions(
                Enabled: true,
                Argb: 0xFFFF7A59,
                ThicknessPx: 14,
                CornerRadiusPx: HaloGeometry.DefaultCornerRadiusPx,
                Opacity: 1.0,
                Style: HaloStyleKind.Soft,
                SpreadPx: 24,
                IntensityPercent: 55),
            TestSprites.Face,
            new SpriteRenderOptions(48, 1.0, true),
            ElapsedMs: 0,
            Opacity: 1.0,
            Scale: scale,
            OffsetYPx: 0.0,
            SpriteBox: SpriteBox,
            MaskRect: mask);

    private static byte AlphaAt(RenderResult result, int x, int y)
        => result.BgraPremultiplied[(y * result.Width * 4) + (x * 4) + 3];

    /// <summary>Sum of alpha over every pixel of the anchor.</summary>
    private static long AnchorAlphaSum(RenderResult result)
    {
        var anchor = Anchor;
        long sum = 0;
        for (var y = anchor.Top; y < anchor.Bottom; y++)
        {
            for (var x = anchor.Left; x < anchor.Right; x++)
            {
                sum += AlphaAt(result, x, y);
            }
        }

        return sum;
    }

    [Theory]
    [InlineData(0.18)]
    [InlineData(0.50)]
    [InlineData(0.90)]
    public void EveryPixelOfTheAnchorIsClearedAtEachStageOfTheAnimation(double scale)
    {
        var result = Renderer.ComposeOverlayFrame(Request(scale, Anchor));

        Assert.Equal(0, AnchorAlphaSum(result));
    }

    [Fact]
    public void TheClearedAreaMatchesTheAnchorExactly()
    {
        var result = Renderer.ComposeOverlayFrame(Request(1.0, Anchor));

        // One pixel inside each corner of the anchor: transparent.
        Assert.Equal(0, AlphaAt(result, Anchor.Left + 1, Anchor.Top + 1));
        Assert.Equal(0, AlphaAt(result, Anchor.Right - 2, Anchor.Top + 1));
        Assert.Equal(0, AlphaAt(result, Anchor.Left + 1, Anchor.Bottom - 2));
        Assert.Equal(0, AlphaAt(result, Anchor.Right - 2, Anchor.Bottom - 2));

        // The halo just outside the anchor survives: the mask must not eat it.
        Assert.True(AlphaAt(result, Anchor.Left - 3, Anchor.MidY) > 20);
    }

    [Fact]
    public void TheMaskClearsTwoPixelsBeyondTheAnchor()
    {
        var result = Renderer.ComposeOverlayFrame(Request(1.0, Anchor));

        // §2.3 asks for a 2 px outset so the anti-aliased edge of the halo
        // cannot peek around the text.
        Assert.True(AlphaAt(result, Anchor.Left - 2, Anchor.MidY) == 0, "left outset");
        Assert.True(AlphaAt(result, Anchor.MidX, Anchor.Top - 2) == 0, "top outset");
    }

    [Fact]
    public void TheOutsetDoesNotGrowBeyondTwoPixels()
    {
        var result = Renderer.ComposeOverlayFrame(Request(1.0, Anchor));

        // Four pixels out is halo territory again.
        Assert.True(AlphaAt(result, Anchor.Left - 4, Anchor.MidY) > 0);
    }

    [Fact]
    public void AtEmergenceScaleTheSpriteSitsOnTheAnchorCentreAndIsErased()
    {
        // Without the mask the shrunken sprite would be a dot in the middle of
        // the text: this is the renderer half of the U2 fix.
        var unmasked = Renderer.ComposeOverlayFrame(Request(EmergenceScale, mask: null));
        Assert.True(AlphaAt(unmasked, Anchor.MidX, Anchor.MidY) > 0);

        var masked = Renderer.ComposeOverlayFrame(Request(EmergenceScale, Anchor));
        Assert.Equal(0, AlphaAt(masked, Anchor.MidX, Anchor.MidY));
    }

    [Fact]
    public void TheSpriteItselfStillDrawsOutsideTheAnchor()
    {
        var result = Renderer.ComposeOverlayFrame(Request(1.0, Anchor));

        var centre = AlphaAt(result, SpriteBox.MidX, SpriteBox.MidY);
        Assert.True(centre > 200, "expected the sprite at the box centre, got alpha " + centre);
    }

    [Fact]
    public void AMaskWithoutASpriteLeavesTheHaloAlone()
    {
        var request = Request(1.0, Anchor) with { Sprite = null };

        var masked = Renderer.ComposeOverlayFrame(request);
        var plain = Renderer.ComposeOverlayFrame(Request(1.0, mask: null) with { Sprite = null });

        // No sprite means nothing to erase: the frame with a mask rectangle is
        // pixel-for-pixel the frame without one. (Since M2-4K the halo paints
        // nothing inside the selection at all, so "the halo is unchanged" can no
        // longer be read as "the middle is lit".)
        Assert.Equal(plain.BgraPremultiplied, masked.BgraPremultiplied);
        Assert.Equal(0, AlphaAt(masked, Anchor.MidX, Anchor.MidY));
    }
}
