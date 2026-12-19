using ClipSprite.Core.Halo;
using ClipSprite.Sprites.Render;
using Xunit;

namespace ClipSprite.Sprites.Tests.Render;

/// <summary>
/// Pins the falloff numbers to the reference demo's formulas (task book §2.2 and
/// M2-4J §4 F-3..F-6).
/// </summary>
/// <remarks>
/// Task M2-4J split the soft style's two terms: the near term is the bright core
/// and moves with the <em>thickness</em> setting (F-5), the far term is the tail
/// and moves with <em>spread</em> (F-5), and an edge ramp fades both in from the
/// outline (F-6). Every expected value below is recomputed from those formulas
/// in the assertion rather than copied from a run.
/// </remarks>
public sealed class HaloProfileTests
{
    [Theory]
    [InlineData(10)]
    [InlineData(55)]
    [InlineData(100)]
    public void PeakIsIntensityOverOneHundred(int intensity) =>
        Assert.Equal(intensity / 100.0, HaloProfile.Peak(intensity), 12);

    [Fact]
    public void PeakIsClampedToTheAllowedBand()
    {
        // Task M2-4H H-5: the intensity slider starts at 0 %, so 0 means 0.
        Assert.Equal(0.00, HaloProfile.Peak(0), 12);
        Assert.Equal(0.00, HaloProfile.Peak(-50), 12);
        Assert.Equal(1.00, HaloProfile.Peak(500), 12);
    }

    // ---------------------------------------------------------------- F-5

    [Theory]
    [InlineData(0, 1.6)]      // the 1.6 px floor wins
    [InlineData(2, 1.6)]      // 2 * 0.52 = 1.04, still under the floor
    [InlineData(20, 10.4)]    // 20 * 0.52
    [InlineData(42, 21.84)]   // the maximum thickness
    public void CoreWidthIsFiftyTwoHundredthsOfThicknessWithAFloor(int thickness, double expected) =>
        Assert.Equal(expected, HaloProfile.CoreWidth(thickness), 12);

    [Theory]
    [InlineData(2, 20, 20.8)]    // max(core * 2 = 20.8, 2 * 1.05) - the core wins
    [InlineData(30, 20, 31.5)]   // 30 * 1.05
    [InlineData(62, 20, 65.1)]   // the maximum spread
    [InlineData(0, 14, 14.56)]   // max(7.28 * 2, 0)
    public void TailWidthIsOnePointOhFiveOfSpreadOrTwiceTheCore(
        int spread,
        int thickness,
        double expected) =>
        Assert.Equal(expected, HaloProfile.TailWidth(spread, thickness), 12);

    /// <summary>
    /// F-5 criterion: with the spread held at 40 and the intensity at 70 %, the
    /// core's falloff at 8 px must be strictly wider for a thicker band.
    /// </summary>
    [Fact]
    public void Thickness_widens_the_core()
    {
        const int spread = 40;
        const int intensity = 70;
        const double distance = 8.0;

        var thin = HaloProfile.SoftCore(distance, spread, 2);
        var medium = HaloProfile.SoftCore(distance, spread, 20);
        var thick = HaloProfile.SoftCore(distance, spread, 42);

        Assert.True(thin < medium, $"thickness 2 -> {thin:F5} was not under 20 -> {medium:F5}");
        Assert.True(medium < thick, $"thickness 20 -> {medium:F5} was not under 42 -> {thick:F5}");

        // And the full profile follows once the ramp has reached 1: at 18 px
        // every band has cleared max(3, thickness * 0.42).
        var fullThin = HaloProfile.Sample(HaloStyleKind.Soft, 18.0, spread, 2, intensity);
        var fullMedium = HaloProfile.Sample(HaloStyleKind.Soft, 18.0, spread, 20, intensity);
        var fullThick = HaloProfile.Sample(HaloStyleKind.Soft, 18.0, spread, 42, intensity);

        Assert.True(
            fullThin < fullMedium && fullMedium < fullThick,
            $"full alpha was not increasing: {fullThin:F5} / {fullMedium:F5} / {fullThick:F5}");
    }

    /// <summary>
    /// F-5 criterion: with the thickness held at 20 px and the intensity at
    /// 70 %, the tail at 40 px must be strictly longer for a wider spread.
    /// </summary>
    [Fact]
    public void Spread_extends_the_tail()
    {
        const int thickness = 20;
        const int intensity = 70;
        const double distance = 40.0;

        var narrow = HaloProfile.Sample(HaloStyleKind.Soft, distance, 2, thickness, intensity);
        var medium = HaloProfile.Sample(HaloStyleKind.Soft, distance, 30, thickness, intensity);
        var wide = HaloProfile.Sample(HaloStyleKind.Soft, distance, 62, thickness, intensity);

        Assert.True(narrow < medium, $"spread 2 -> {narrow:F5} was not under 30 -> {medium:F5}");
        Assert.True(medium < wide, $"spread 30 -> {medium:F5} was not under 62 -> {wide:F5}");
    }

    // ---------------------------------------------------------------- F-6

    /// <summary>
    /// F-6 criterion: the halo is dark on the outline and dark just outside it,
    /// under a quarter of its strength six pixels out, so the band never reads
    /// as a hard ring.
    /// </summary>
    [Fact]
    public void Edge_ramp_starts_at_zero()
    {
        const int spread = 24;
        const int thickness = 14;
        const int intensity = 55;
        const double reference = 6.0;

        var atZero = HaloProfile.Inward(HaloStyleKind.Soft, 0.0, spread, thickness, intensity);
        var justOutside = HaloProfile.Inward(HaloStyleKind.Soft, 0.5, spread, thickness, intensity);
        var atSix = HaloProfile.Inward(HaloStyleKind.Soft, reference, spread, thickness, intensity);

        Assert.Equal(0.0, atZero, 12);
        Assert.True(atSix > 0.0, "the reference distance must be lit");
        Assert.True(
            justOutside < atSix * 0.25,
            $"0.5 px -> {justOutside:F5} was not under a quarter of 6 px -> {atSix:F5}");
    }

    [Theory]
    [InlineData(0)]     // the 3 px floor governs
    [InlineData(14)]
    [InlineData(42)]
    public void EdgeRampReachesFullStrengthAtItsLength(int thickness)
    {
        var rampLength = Math.Max(HaloProfile.MinRampPx, thickness * HaloProfile.RampPerThickness);

        Assert.Equal(0.0, HaloProfile.EdgeRamp(0.0, thickness), 12);
        Assert.Equal(1.0, HaloProfile.EdgeRamp(rampLength, thickness), 12);
        Assert.Equal(1.0, HaloProfile.EdgeRamp(rampLength * 4, thickness), 12);

        var previous = -1.0;
        for (var d = 0.0; d <= rampLength; d += rampLength / 12)
        {
            var value = HaloProfile.EdgeRamp(d, thickness);
            Assert.True(value >= previous, $"the ramp fell at {d}: {value} < {previous}");
            previous = value;
        }
    }

    // ---------------------------------------------------------------- F-3

    [Theory]
    [InlineData(14, 2)]     // max(14, 2 * 2.2 + 14) = 18.4
    [InlineData(14, 24)]    // 24 * 2.2 + 14 = 66.8
    [InlineData(14, 62)]    // 62 * 2.2 + 14 = 150.4
    [InlineData(42, 62)]    // 62 * 2.2 + 42 = 178.4
    public void BandDepth_grows_with_spread(int thickness, int spread)
    {
        // Recomputed here rather than copied, so the constant has one home.
        var expected = (int)Math.Ceiling(Math.Max(thickness, (spread * 2.2) + thickness));

        Assert.Equal(expected, HaloProfile.BandDepth(thickness, spread));
    }

    [Fact]
    public void BandDepth_is_clamped_to_half_the_window()
    {
        // A 360 x 200 preview: half the smaller side is 100, so a 179 px band
        // cannot meet itself across the window.
        Assert.Equal(100, HaloProfile.BandDepth(14, 62, 360, 200));
        Assert.Equal(100, HaloProfile.BandDepth(42, 62, 360, 200));

        // Under the clamp the raw formula still governs.
        Assert.Equal(19, HaloProfile.BandDepth(14, 2, 360, 200));

        // And a band can never be thinner than one pixel.
        Assert.Equal(1, HaloProfile.BandDepth(0, 0));
        Assert.Equal(1, HaloProfile.BandDepth(-5, -5));
    }

    /// <summary>
    /// F-3: the raster's table reaches exactly as far as the band is deep, so
    /// the painted band and the measured band can never disagree. The band
    /// rectangle here is twice as deep as the profile allows, and the paint
    /// stops at the profile's depth anyway.
    /// </summary>
    [Theory]
    [InlineData(14, 2)]
    [InlineData(14, 24)]
    [InlineData(42, 62)]
    public void RasterReach_matches_band_depth(int thickness, int spread)
    {
        var depth = HaloProfile.BandDepth(thickness, spread);
        var width = depth * 2;

        var bands = new[]
        {
            new HaloBandRect(new PixelRect(0, 0, width, 60), HaloEdgeMask.Left),
        };

        var halo = new HaloOptions(
            true,
            0xFFFF7A59,
            thickness,
            HaloGeometry.DefaultCornerRadiusPx,
            1.0,
            HaloStyleKind.Soft,
            spread,
            100,
            null);

        var buffer = HaloRaster.RenderBands(width, 60, bands, halo, 255, 1);

        var lastLit = -1;
        for (var x = 0; x < width; x++)
        {
            var alpha = buffer[(((30 * width) + x) * 4) + 3];
            if (alpha > 0)
            {
                lastLit = x;
            }
        }

        // The soft profile is exponential and never reaches exactly zero, so the
        // last lit column is the table's own last entry: the reach itself.
        Assert.Equal(depth, lastLit);
    }

    [Fact]
    public void BandDepthGrowsWithSpreadMonotonically()
    {
        var previous = 0;
        foreach (var spread in new[] { 0, 2, 8, 24, 40, 62 })
        {
            var depth = HaloProfile.BandDepth(14, spread);
            Assert.True(depth >= previous, $"depth fell at spread {spread}: {depth} < {previous}");
            previous = depth;
        }
    }

    // ---------------------------------------------------------------- pad

    [Theory]
    [InlineData(0, 0, 18)]
    [InlineData(24, 14, 72)]      // both terms exist: 24*2.4+14 = 71.6, rounded up
    [InlineData(0, 14, 18)]       // the 18 px floor wins
    [InlineData(48, 40, 156)]     // 48*2.4+40 = 155.2
    public void PadIsSpreadTimesTwoPointFourPlusThicknessWithAFloor(int spread, int thickness, int expected) =>
        Assert.Equal(expected, HaloProfile.Pad(spread, thickness));

    [Fact]
    public void CornerRadiusIsTwelveForAWindowAndSixForASelection()
    {
        // Task M2-4K: the prototype's own radii (`roundRect(...,12,...)` for the
        // window card, 6 for the selection strips).
        Assert.Equal(12, HaloProfile.CornerRadiusPx(wholeWindow: true));
        Assert.Equal(6, HaloProfile.CornerRadiusPx(wholeWindow: false));
    }

    /// <summary>
    /// Task M2-4K: the prototype skips every pixel at or inside the outline
    /// (<c>if (sd &lt;= 0) continue</c>), so the selected text is never tinted
    /// by its own halo.
    /// </summary>
    [Theory]
    [InlineData(HaloStyleKind.Soft)]
    [InlineData(HaloStyleKind.Inner)]
    [InlineData(HaloStyleKind.Solid)]
    public void NothingIsPaintedAtOrInsideTheOutline(HaloStyleKind kind)
    {
        Assert.Equal(0.0, HaloProfile.Outward(kind, -12, 24, 14, 55), 12);
        Assert.Equal(0.0, HaloProfile.Outward(kind, -0.25, 24, 14, 55), 12);
        Assert.Equal(0.0, HaloProfile.Outward(kind, 0, 24, 14, 55), 12);
        Assert.True(HaloProfile.Outward(kind, 0.25, 24, 14, 55) >= 0.0);
    }

    /// <summary>
    /// Task M2-4K: the prototype composites soft and inner twice
    /// (<c>1 - (1 - w)^2</c>) and solid once. Two layers is where the glow's
    /// density comes from.
    /// </summary>
    [Theory]
    [InlineData(0.0, 0.0)]
    [InlineData(0.25, 0.4375)]
    [InlineData(0.55, 0.7975)]
    [InlineData(1.0, 1.0)]
    public void SoftAndInnerArePaintedTwiceAndSolidOnce(double weight, double expected)
    {
        Assert.Equal(expected, HaloProfile.Composite(HaloStyleKind.Soft, weight), 12);
        Assert.Equal(expected, HaloProfile.Composite(HaloStyleKind.Inner, weight), 12);
        Assert.Equal(weight, HaloProfile.Composite(HaloStyleKind.Solid, weight), 12);
    }

    // ------------------------------------------------------------- styles

    [Fact]
    public void SoftOutwardDecaysMonotonicallyPastTheRamp()
    {
        // F-6: the first few pixels rise from zero, so the monotone run starts
        // after the ramp (max(3, 14 * 0.42) = 5.88).
        var previous = double.MaxValue;
        for (var d = 6.0; d <= 80.0; d += 2.0)
        {
            var value = HaloProfile.Outward(HaloStyleKind.Soft, d, 24, 14, 55);
            Assert.True(value <= previous + 1e-12, $"value rose at {d}: {value} > {previous}");
            previous = value;
        }
    }

    [Fact]
    public void InnerOutwardDiesWithinTheBandByAGivenThreeExponent()
    {
        var peak = HaloProfile.Peak(55);
        var thickness = 14;

        // F-5: max((1 - d/t)^1.6, 0.5) inside the 1.5 px floor; at half a pixel
        // the body is still the larger of the two.
        Assert.Equal(
            Math.Max(peak * Math.Pow(1.0 - (0.5 / thickness), 1.6), peak * 0.5),
            HaloProfile.Outward(HaloStyleKind.Inner, 0.5, 24, thickness, 55),
            12);
        Assert.Equal(
            peak * Math.Pow(1.0 - (10.0 / thickness), 1.6),
            HaloProfile.Outward(HaloStyleKind.Inner, 10.0, 24, thickness, 55),
            12);
    }

    [Fact]
    public void SolidOutwardHasACoreASkirtAndAnEdge()
    {
        var peak = HaloProfile.Peak(55);

        Assert.Equal(peak * 0.95, HaloProfile.Outward(HaloStyleKind.Solid, 2.0, 24, 14, 55), 12);

        // Halfway through the skirt: 1 - (7 - 2.5) / 14.
        Assert.Equal(
            peak * 0.22 * Math.Pow(1.0 - (4.5 / 14.0), 1.4),
            HaloProfile.Outward(HaloStyleKind.Solid, 7.0, 24, 14, 55),
            12);

        Assert.Equal(0.0, HaloProfile.Outward(HaloStyleKind.Solid, 15.0, 24, 14, 55), 12);
        Assert.Equal(0.0, HaloProfile.Outward(HaloStyleKind.Solid, 40.0, 24, 14, 55), 12);
    }

    [Fact]
    public void SoftInwardUsesTheFiftyFiveFortyFiveSplit()
    {
        var peak = HaloProfile.Peak(55);
        var core = HaloProfile.CoreWidth(14);
        var tail = HaloProfile.TailWidth(24, 14);

        // F-6: the outline itself is dark; the split shows one ramp-length out.
        Assert.Equal(0.0, HaloProfile.Inward(HaloStyleKind.Soft, 0, 24, 14, 55), 12);
        Assert.Equal(
            peak * ((0.55 * Math.Exp(-9.0 / core)) + (0.45 * Math.Exp(-9.0 / tail))),
            HaloProfile.Inward(HaloStyleKind.Soft, 9.0, 24, 14, 55),
            12);
    }

    [Fact]
    public void SoftInwardIsMonotonePastTheRamp()
    {
        var peak = HaloProfile.Peak(55);
        var previous = double.MaxValue;

        var rampLength = Math.Max(HaloProfile.MinRampPx, 14 * HaloProfile.RampPerThickness);
        for (var d = rampLength; d <= 200.0; d += 1.0)
        {
            var value = HaloProfile.Inward(HaloStyleKind.Soft, d, 24, 14, 55);
            Assert.True(value <= previous + 1e-12, $"value rose at {d}");
            Assert.InRange(value, 0.0, peak + 1e-12);
            previous = value;
        }
    }

    [Fact]
    public void InnerInwardKeepsAFrameFloorAndStopsAtThickness()
    {
        var peak = HaloProfile.Peak(55);

        // Inside the 1.5 px floor the value is the larger of the body and 0.5.
        Assert.Equal(
            Math.Max(peak * Math.Pow(1.0 - (1.0 / 14.0), 1.6), peak * 0.5),
            HaloProfile.Inward(HaloStyleKind.Inner, 1.0, 24, 14, 55),
            12);

        // At the band's end the exponent has driven it to zero.
        Assert.Equal(0.0, HaloProfile.Inward(HaloStyleKind.Inner, 14.0, 24, 14, 55), 12);
        Assert.Equal(0.0, HaloProfile.Inward(HaloStyleKind.Inner, 40.0, 24, 14, 55), 12);
    }

    [Fact]
    public void InnerInwardBodyFollowsTheOnePointSixExponent()
    {
        var peak = HaloProfile.Peak(55);
        var expected = peak * Math.Pow(1.0 - (7.0 / 14.0), 1.6);

        Assert.Equal(expected, HaloProfile.Inward(HaloStyleKind.Inner, 7.0, 24, 14, 55), 12);
        Assert.True(
            HaloProfile.Inward(HaloStyleKind.Inner, 10.0, 24, 14, 55) <= peak * 0.5,
            "the frame floor must not bleed past the first pixels");
    }

    [Fact]
    public void SolidInwardHasALitFrameAFaintSkirtAndZeroBeyondThickness()
    {
        var peak = HaloProfile.Peak(55);

        Assert.Equal(peak * 0.95, HaloProfile.Inward(HaloStyleKind.Solid, 2.0, 24, 14, 55), 12);
        Assert.Equal(
            peak * 0.22 * Math.Pow(1.0 - (4.5 / 14.0), 1.4),
            HaloProfile.Inward(HaloStyleKind.Solid, 7.0, 24, 14, 55),
            12);

        // The skirt's own formula still has a little left at t = thickness; the
        // spec cuts it there, so the next pixel past the band is dark.
        Assert.True(HaloProfile.Inward(HaloStyleKind.Solid, 14.0, 24, 14, 55) > 0.0);
        Assert.Equal(0.0, HaloProfile.Inward(HaloStyleKind.Solid, 15.0, 24, 14, 55), 12);
    }

    [Fact]
    public void SolidOuterSkirtFadesOverSixPixels()
    {
        var peak = HaloProfile.Peak(55);

        Assert.Equal(peak * 0.30, HaloProfile.SolidOuterSkirt(0.0, 55), 12);
        Assert.Equal(peak * 0.15, HaloProfile.SolidOuterSkirt(3.0, 55), 12);
        Assert.Equal(0.0, HaloProfile.SolidOuterSkirt(6.0, 55), 12);
        Assert.Equal(0.0, HaloProfile.SolidOuterSkirt(-4.0, 55), 12);
    }

    [Fact]
    public void NaNDistanceReadsAsTheEdgeInsteadOfPropagating()
    {
        // M2-4K: a NaN reads as the outline, which paints nothing outward.
        Assert.Equal(0.0, HaloProfile.Outward(HaloStyleKind.Soft, double.NaN, 24, 14, 55), 12);

        // F-6: the edge itself is dark for soft, and NaN must not become NaN.
        Assert.Equal(0.0, HaloProfile.Inward(HaloStyleKind.Soft, double.NaN, 24, 14, 55), 12);
    }

    [Fact]
    public void EveryStyleStaysInsideTheZeroToOneBandAcrossTheWholeRange()
    {
        foreach (var kind in new[] { HaloStyleKind.Soft, HaloStyleKind.Inner, HaloStyleKind.Solid })
        {
            for (var d = -20.0; d <= 200.0; d += 0.5)
            {
                Assert.InRange(HaloProfile.Outward(kind, d, 24, 14, 55), 0.0, 1.0);
                Assert.InRange(HaloProfile.Inward(kind, d, 24, 14, 55), 0.0, 1.0);
            }
        }
    }
}
