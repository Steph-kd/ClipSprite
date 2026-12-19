using ClipSprite.Sprites.Render;
using SkiaSharp;
using Xunit;

namespace ClipSprite.Sprites.Tests.Render;

/// <summary>
/// The measured profile of the soft halo, read out of a rendered frame the same
/// way the screenshot check reads it: a horizontal line of alphas marching out
/// from the selection's edge.
/// </summary>
public sealed class SoftHaloTests
{
    private const int Width = 240;
    private const int Height = 160;
    private const int Intensity = 55;

    private static SKRectI Content => new(60, 60, 180, 100);

    private static readonly SkiaSpriteRenderer Renderer = new();

    private static OverlayFrameRequest Request(
        HaloStyleKind style = HaloStyleKind.Soft,
        int spread = 24,
        int thickness = 14,
        int intensity = Intensity,
        double opacity = 1.0,
        bool inward = false,
        IReadOnlyList<HaloGradientStop>? gradient = null,
        SKRectI? content = null) =>
        new(
            Width,
            Height,
            content ?? Content,
            new HaloOptions(
                true,
                0xFFFF7A59,
                thickness,
                HaloGeometry.DefaultCornerRadiusPx,
                1.0,
                style,
                spread,
                intensity,
                gradient),
            Sprite: null,
            new SpriteRenderOptions(48, 1.0, true),
            ElapsedMs: 0,
            Opacity: opacity,
            HaloInward: inward);

    private static byte Alpha(RenderResult result, int x, int y) =>
        result.BgraPremultiplied[(((y * result.Width) + x) * 4) + 3];

    /// <summary>Alpha at <paramref name="distance"/> pixels outside the left edge, at mid height.</summary>
    private static byte Outward(RenderResult result, int distance) =>
        Alpha(result, Content.Left - 1 - distance, Content.MidY);

    [Fact]
    public void SoftFadesFromTheContentEdgeOutward()
    {
        var result = Renderer.ComposeOverlayFrame(Request());

        // F-6: the ramp keeps the first few pixels dark, so the monotone run
        // starts after max(3, thickness * 0.42) = 5.88 px.
        var previous = 256;
        for (var distance = 6; distance < 40; distance += 2)
        {
            var value = Outward(result, distance);
            Assert.True(value <= previous, $"alpha rose at {distance}: {value} > {previous}");
            previous = value;
        }
    }

    [Fact]
    public void SoftHasAtLeastThreeDistinctBrightnessLevels()
    {
        var result = Renderer.ComposeOverlayFrame(Request());
        var levels = new HashSet<byte>();

        for (var distance = 0; distance < 30; distance++)
        {
            levels.Add(Outward(result, distance));
        }

        Assert.True(levels.Count >= 3, $"only {levels.Count} levels: {string.Join(",", levels)}");
    }

    [Fact]
    public void SoftHasNoSecondBrightLineInsideTheBand()
    {
        var result = Renderer.ComposeOverlayFrame(Request());
        var previous = 256;

        for (var distance = 6; distance < 30; distance++)
        {
            var value = Outward(result, distance);
            Assert.True(value <= previous, $"a bright line reappeared at {distance}");
            previous = value;
        }
    }

    [Fact]
    public void TheInteriorIsLeftAlone()
    {
        var result = Renderer.ComposeOverlayFrame(Request());

        // Task M2-4K: the prototype paints nothing at or inside the selection
        // (`if (sd <= 0) continue`), so the text under the halo keeps its own
        // colour instead of being tinted by its own glow.
        Assert.Equal(0, Alpha(result, Content.MidX, Content.MidY));
        Assert.Equal(0, Alpha(result, Content.Left + 10, Content.MidY));
        Assert.Equal(0, Alpha(result, Content.Right - 10, Content.MidY));
    }

    [Fact]
    public void EveryPixelAtTheSameDistanceAgrees()
    {
        var result = Renderer.ComposeOverlayFrame(Request());

        // The same distance from the same edge reads the same anywhere along it,
        // so the falloff is a function of distance and nothing else.
        Assert.Equal(
            Alpha(result, Content.Left - 7, Content.Top + 10),
            Alpha(result, Content.Left - 7, Content.Bottom - 10));
    }

    [Fact]
    public void SoftStopsAtTheWindowEdgeInsteadOfCuttingOffBright()
    {
        var content = new SKRectI(2, 30, 120, 90);
        var result = Renderer.ComposeOverlayFrame(Request(content: content));

        // Task M2-4J F-6: the ramp keeps the outermost column dark, so a window
        // whose content lies two pixels from its edge never ends on a bright
        // block.
        var atEdge = Alpha(result, 0, content.MidY);
        Assert.InRange(atEdge, 20, 90);

        // Six pixels off the content's own top edge, away from the window
        // border, the band is at full strength: the dim pixel is the window
        // edge, not the halo.
        var band = Alpha(result, content.MidX, content.Top - 7);
        Assert.True(band > atEdge, $"window edge {atEdge} was not dimmer than the band {band}");
    }

    [Fact]
    public void SoftIsBrighterAtFullIntensityThanAtHalf()
    {
        var full = Renderer.ComposeOverlayFrame(Request(intensity: 100));
        var half = Renderer.ComposeOverlayFrame(Request(intensity: 50));

        Assert.True(Outward(full, 4) > Outward(half, 4));
    }

    [Fact]
    public void SoftScalesWithOpacity()
    {
        var full = Renderer.ComposeOverlayFrame(Request());
        var quarter = Renderer.ComposeOverlayFrame(Request(opacity: 0.25));

        // F-4: one layer scales linearly, so a quarter opacity keeps a quarter
        // of the alpha (rounding at the 0-255 endpoints is the only slack).
        var ratio = Outward(quarter, 4) / (double)Outward(full, 4);
        Assert.InRange(ratio, 0.20, 0.30);
        Assert.InRange(Outward(quarter, 4), (Outward(full, 4) / 4) - 2, (Outward(full, 4) / 4) + 2);
    }

    /// <summary>
    /// M2-4K criterion: soft is painted twice, so half the intensity is the
    /// composite of half the weight - <c>1 - (1 - w/2)^2</c> against
    /// <c>1 - (1 - w)^2</c> - and not half the alpha.
    /// </summary>
    [Fact]
    public void Intensity_half_follows_the_two_layer_composite()
    {
        var full = Renderer.ComposeOverlayFrame(Request(intensity: 100));
        var half = Renderer.ComposeOverlayFrame(Request(intensity: 50));

        // The brightest pixel anywhere in the band is the peak.
        var fullPeak = 0;
        var halfPeak = 0;
        for (var distance = 0; distance < 16; distance++)
        {
            fullPeak = Math.Max(fullPeak, Outward(full, distance));
            halfPeak = Math.Max(halfPeak, Outward(half, distance));
        }

        Assert.True(fullPeak > 0, "the full-intensity band was blank");

        // Undo the composite on the full frame to recover the profile's own
        // weight, halve it, and composite again.
        var weight = 1.0 - Math.Sqrt(1.0 - (fullPeak / 255.0));
        var expected = 255.0 * (1.0 - Math.Pow(1.0 - (weight / 2.0), 2));

        Assert.InRange(halfPeak, expected - 3, expected + 3);
        Assert.InRange(halfPeak / (double)fullPeak, 0.5, 0.8);
    }

    /// <summary>F-4 criterion: at 0 % the halo paints nothing at all.</summary>
    [Fact]
    public void Intensity_zero_is_invisible()
    {
        var result = Renderer.ComposeOverlayFrame(Request(intensity: 0));

        for (var distance = 0; distance < 40; distance++)
        {
            Assert.Equal(0, Outward(result, distance));
        }
    }

    [Fact]
    public void ZeroSpreadStillDrawsACoreInsteadOfThrowing()
    {
        var result = Renderer.ComposeOverlayFrame(Request(spread: 0));

        Assert.True(Outward(result, 0) > 0);
        Assert.True(Outward(result, 40) < Outward(result, 0));
    }

    [Fact]
    public void AGradientNoLongerChangesTheBand()
    {
        // The gradient controls were removed from the settings page, and the
        // demo has no gradient; the field stays for compatibility but the
        // renderer must ignore it.
        var plain = Renderer.ComposeOverlayFrame(Request());
        var gradient = Renderer.ComposeOverlayFrame(Request(gradient: HaloGradient.Build(
            0xFFFF7A59,
            HaloGradientMode.Manual,
            0xFF06D6A0,
            outerLight: true)));

        Assert.Equal(plain.BgraPremultiplied, gradient.BgraPremultiplied);
    }

    [Fact]
    public void InnerStopsInsideTheBandInsteadOfFillingTheWindow()
    {
        var result = Renderer.ComposeOverlayFrame(Request(style: HaloStyleKind.Inner, thickness: 14));

        Assert.True(Outward(result, 1) > 0);
        // Well past the band the glow is nearly gone; the second layer doubles
        // a faint value rather than reviving it.
        Assert.InRange(Outward(result, 30), 0, 16);
    }

    [Fact]
    public void SolidHasALitCoreASkirtAndThenNothing()
    {
        var result = Renderer.ComposeOverlayFrame(Request(style: HaloStyleKind.Solid, thickness: 14));

        Assert.True(Outward(result, 1) > 100);
        Assert.True(Outward(result, 8) < Outward(result, 1));
        Assert.Equal(0, Outward(result, 20));
    }

    [Fact]
    public void TheWholeWindowHaloComesInFromTheFrame()
    {
        var window = new SKRectI(8, 8, Width - 8, Height - 8);
        var result = Renderer.ComposeOverlayFrame(Request(inward: true, content: window));

        // Inside the frame the ramp darkens the outermost pixels (F-6), the
        // band peaks a few pixels in, and then it dims with distance.
        var atEdge = Alpha(result, window.Left + 1, window.MidY);
        var peak = Alpha(result, window.Left + 6, window.MidY);
        var deeper = Alpha(result, window.Left + 20, window.MidY);
        Assert.True(peak > atEdge, $"the ramp did not fade the edge: {atEdge} -> {peak}");
        Assert.True(peak > deeper, $"the band did not dim inward: {peak} -> {deeper}");
        Assert.True(deeper > 0);

        // Outside the frame nothing is painted for soft.
        Assert.Equal(0, Alpha(result, 2, window.MidY));
    }

    [Fact]
    public void AnEmptyContentRectDrawsNothingForAnyStyle()
    {
        foreach (var style in new[] { HaloStyleKind.Soft, HaloStyleKind.Inner, HaloStyleKind.Solid })
        {
            var result = Renderer.ComposeOverlayFrame(Request(style: style, content: SKRectI.Empty));

            for (var x = 0; x < Width; x += 9)
            {
                for (var y = 0; y < Height; y += 9)
                {
                    Assert.Equal(0, Alpha(result, x, y));
                }
            }
        }
    }

    [Fact]
    public void AnUnknownStyleIdFallsBackToSoftWithoutABlankFrame()
    {
        var kind = HaloStyleRegistry.Resolve("no-such-style").Kind;
        var result = Renderer.ComposeOverlayFrame(Request(style: kind));

        Assert.Equal(HaloStyleKind.Soft, kind);
        Assert.True(Outward(result, 1) > 0);
    }
}
