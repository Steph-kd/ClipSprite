using ClipSprite.Sprites;
using ClipSprite.Sprites.Render;
using SkiaSharp;
using Xunit;

namespace ClipSprite.Sprites.Tests.Render;

/// <summary>
/// Pixel-level checks on a whole overlay frame. These are the assertions the
/// screenshots are then compared against: the frame the window is handed must
/// really contain the halo colour outside the outline, the sprite where it was
/// placed, and nothing at all over the anchor once the mask is erased.
/// </summary>
public sealed class OverlayCompositionTests
{
    private const int Width = 240;
    private const int Height = 160;

    /// <summary>The anchor, inset from the window by the halo padding.</summary>
    private static SKRectI Content => new(60, 60, 180, 100);

    private static readonly SkiaSpriteRenderer Renderer = new();

    private static OverlayFrameRequest Request(
        bool halo = true,
        SpriteDefinition? sprite = null,
        double opacity = 1.0,
        double scale = 1.0,
        double offsetY = 0.0,
        uint haloArgb = 0xFFFF7A59,
        HaloStyleKind style = HaloStyleKind.Soft,
        SKRectI? spriteBox = null,
        SKRectI? mask = null,
        bool inward = false) =>
        new(
            Width,
            Height,
            Content,
            new HaloOptions(
                halo,
                haloArgb,
                14,
                HaloGeometry.DefaultCornerRadiusPx,
                1.0,
                style,
                SpreadPx: 24,
                IntensityPercent: 55),
            sprite,
            new SpriteRenderOptions(48, 1.0, true),
            ElapsedMs: 0,
            Opacity: opacity,
            Scale: scale,
            OffsetYPx: offsetY,
            SpriteBox: spriteBox,
            MaskRect: mask,
            HaloInward: inward);

    private static (byte B, byte G, byte R, byte A) Pixel(RenderResult result, int x, int y)
    {
        var index = (y * result.Width * 4) + (x * 4);
        return (
            result.BgraPremultiplied[index],
            result.BgraPremultiplied[index + 1],
            result.BgraPremultiplied[index + 2],
            result.BgraPremultiplied[index + 3]);
    }

    [Fact]
    public void AHaloOnlyFrameIsBrightJustOutsideTheOutlineAndFaintInsideIt()
    {
        var result = Renderer.ComposeOverlayFrame(Request());

        // Task M2-4J F-6 with the M2-4K composite: the soft profile is ramped in
        // from the outline and painted twice. Two pixels out the ramp is still
        // climbing, so the band is faint there and peaks a few pixels further out.
        var outside = Pixel(result, Content.Left - 2, Content.MidY);
        Assert.InRange(outside.A, 25, 60);

        var peak = Pixel(result, Content.Left - 7, Content.MidY);
        Assert.True(peak.A > outside.A, $"the band did not brighten inwards: {outside.A} -> {peak.A}");

        // Inside the outline nothing is painted at all (M2-4K): the glow belongs
        // to the air around the selection, not to the selection itself.
        Assert.Equal(0, Pixel(result, Content.Left + 6, Content.MidY).A);

        // Far away from the shape there is nothing to draw.
        Assert.Equal(0, Pixel(result, 2, 2).A);
    }

    [Fact]
    public void TheHaloColourComesFromTheSettings()
    {
        var result = Renderer.ComposeOverlayFrame(Request(haloArgb: 0xFF06D6A0));
        var edge = Pixel(result, Content.Left - 2, Content.MidY);

        // Premultiplied: green dominates and red is gone.
        Assert.True(edge.G > edge.R, $"expected green, got {edge}");
        Assert.True(edge.G > edge.B, $"expected green, got {edge}");
    }

    [Fact]
    public void HaloOffLeavesNoOutlineAtAll()
    {
        var result = Renderer.ComposeOverlayFrame(Request(halo: false));

        for (var x = 0; x < Width; x += 7)
        {
            for (var y = 0; y < Height; y += 7)
            {
                Assert.Equal(0, Pixel(result, x, y).A);
            }
        }
    }

    [Fact]
    public void ASpriteOnlyFramePutsInkInThePlaceItWasGiven()
    {
        var box = new SKRectI(150, 110, 190, 150);
        var result = Renderer.ComposeOverlayFrame(
            Request(halo: false, sprite: TestSprites.Face, spriteBox: box));

        Assert.True(Pixel(result, box.MidX, box.MidY).A > 0);
        Assert.Equal(0, Pixel(result, 10, 10).A);
    }

    [Fact]
    public void HaloAndSpriteBothLand()
    {
        var box = new SKRectI(150, 110, 190, 150);
        var result = Renderer.ComposeOverlayFrame(Request(sprite: TestSprites.Face, spriteBox: box));

        Assert.True(Pixel(result, Content.Left - 7, Content.MidY).A > 60);
        Assert.True(Pixel(result, box.MidX, box.MidY).A > 0);
    }

    [Fact]
    public void ZeroOpacityDrawsNothing()
    {
        var result = Renderer.ComposeOverlayFrame(
            Request(opacity: 0.0, sprite: TestSprites.Face, spriteBox: new SKRectI(150, 110, 190, 150)));

        for (var x = 0; x < Width; x += 5)
        {
            for (var y = 0; y < Height; y += 5)
            {
                Assert.Equal(0, Pixel(result, x, y).A);
            }
        }
    }

    [Fact]
    public void A_HalfFadedHaloIsDimmerThanTheFullOne()
    {
        var full = Renderer.ComposeOverlayFrame(Request());
        var half = Renderer.ComposeOverlayFrame(Request(opacity: 0.5));

        var fullAlpha = Pixel(full, Content.Left - 2, Content.MidY).A;
        var halfAlpha = Pixel(half, Content.Left - 2, Content.MidY).A;

        // Soft and inner halos are stacked twice from the same peak, so the
        // composite alpha is 1-(1-a)^2 at every distance. Halving the opacity
        // halves each layer's alpha, which the stack turns into a ratio of
        // (1-a/4)/(2-a) against the full frame: a little over a half at every
        // distance, and never below it.
        Assert.True(halfAlpha < fullAlpha, $"half {halfAlpha} vs full {fullAlpha}");
        Assert.InRange(halfAlpha, (int)(fullAlpha * 0.52), (int)(fullAlpha * 0.65));
    }

    [Fact]
    public void AShrunkSpriteStaysOnTheAnchorBecauseThatIsWhereItEmergesFrom()
    {
        // At the emergence scale the sprite is a dot on the anchor's centre, so
        // nothing of it may show outside the anchor.
        var box = new SKRectI(150, 110, 190, 150);
        var result = Renderer.ComposeOverlayFrame(
            Request(halo: false, sprite: TestSprites.Face, spriteBox: box, scale: SkiaSpriteRenderer.EmergenceScale));

        Assert.True(Pixel(result, Content.MidX, Content.MidY).A > 0);
        Assert.Equal(0, Pixel(result, box.MidX, box.MidY).A);
    }

    [Fact]
    public void TheMaskErasesWhateverTheSpriteDrewInsideIt()
    {
        var box = new SKRectI(60, 60, 180, 160);
        var result = Renderer.ComposeOverlayFrame(
            Request(halo: false, sprite: TestSprites.Face, spriteBox: box, mask: Content));

        // Inside the anchor: erased, even though the sprite covers it.
        Assert.Equal(0, Pixel(result, Content.MidX, Content.MidY).A);

        // Below the anchor: the sprite is still there.
        Assert.True(Pixel(result, box.MidX, Content.Bottom + 20).A > 0);
    }

    [Fact]
    public void TheOffsetMovesTheSpriteVertically()
    {
        var box = new SKRectI(100, 20, 140, 60);
        var shifted = Renderer.ComposeOverlayFrame(
            Request(halo: false, sprite: TestSprites.Face, spriteBox: box, offsetY: 30));

        Assert.True(Pixel(shifted, box.MidX, box.MidY + 30).A > 0);
        Assert.Equal(0, Pixel(shifted, box.MidX, box.Top - 10).A);
    }

    [Theory]
    [InlineData(0, 100)]
    [InlineData(100, 0)]
    [InlineData(-5, -5)]
    public void ANonPositiveSizeIsRejected(int width, int height)
    {
        var request = Request() with { Width = width, Height = height };

        if (width > 0 && height > 0)
        {
            Renderer.ComposeOverlayFrame(request);
            return;
        }

        Assert.Throws<ArgumentOutOfRangeException>(() => Renderer.ComposeOverlayFrame(request));
    }
}
