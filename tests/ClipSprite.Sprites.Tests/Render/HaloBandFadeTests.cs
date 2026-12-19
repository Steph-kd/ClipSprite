using ClipSprite.Core.Halo;
using Xunit;

namespace ClipSprite.Sprites.Tests.Render;

/// <summary>
/// Pins the window-band end fade (task book §2.2): the band is lit in the
/// middle, fades to nothing at both ends, and two bands meeting at a corner take
/// the larger weight rather than the sum.
/// </summary>
public sealed class HaloBandFadeTests
{
    [Theory]
    [InlineData(100, 100, 18)]     // 0.18 * 100
    [InlineData(40, 40, 16)]       // 7.2 rounds to 7, floored to 16
    [InlineData(600, 600, 70)]     // 108 capped at 70
    [InlineData(89, 400, 16)]      // 0.18 * 89 = 16.02
    [InlineData(100, 20, 16)]      // the shorter side decides
    public void FadeLengthFollowsTheShorterSideWithBothCaps(int width, int height, int expected) =>
        Assert.Equal(expected, HaloBandFade.FadeLengthPx(width, height));

    [Fact]
    public void FadeLengthTreatsANegativeSideAsZero()
    {
        Assert.Equal(HaloBandFade.MinFadeLengthPx, HaloBandFade.FadeLengthPx(-50, -50));
        Assert.Equal(HaloBandFade.MinFadeLengthPx, HaloBandFade.FadeLengthPx(0, 900));
    }

    [Fact]
    public void TheMiddleOfTheBandIsFullyLit()
    {
        Assert.Equal(1.0, HaloBandFade.Weight(500, 0, 1000, 60), 12);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void TheEndsFadeToNothing(int coordinate)
    {
        // A smoothstep is 0 at the start and grows from there; the first pixel
        // is already lit a little, so the assertion is about the value being
        // small rather than exactly zero.
        var weight = HaloBandFade.Weight(coordinate, 0, 1000, 60);
        Assert.InRange(weight, 0.0, 0.01);
    }

    [Fact]
    public void TheFadeIsMonotoneFromTheEndToTheMiddle()
    {
        var previous = -1.0;
        for (var x = 0; x <= 500; x += 5)
        {
            var weight = HaloBandFade.Weight(x, 0, 1000, 60);
            Assert.True(weight >= previous - 1e-12, $"weight fell at {x}");
            previous = weight;
        }

        Assert.Equal(1.0, previous, 12);
    }

    [Fact]
    public void TheFadeIsSymmetricAboutTheMiddle()
    {
        for (var x = 0; x <= 200; x += 10)
        {
            Assert.Equal(
                HaloBandFade.Weight(x, 0, 1000, 60),
                HaloBandFade.Weight(1000 - x, 0, 1000, 60),
                12);
        }
    }

    [Fact]
    public void AHalfwayPointMatchesTheSmoothstepCurve()
    {
        // t = 0.5 at distance 30 of a 60 px fade: 0.25 * (3 - 1) = 0.5.
        Assert.Equal(0.5, HaloBandFade.Weight(30, 0, 1000, 60), 12);
        Assert.Equal(0.5, HaloBandFade.Weight(15, 0, 1000, 30), 12);
    }

    [Fact]
    public void AReversedBandMeasuresFromItsOwnEnds()
    {
        Assert.Equal(
            HaloBandFade.Weight(30, 0, 1000, 60),
            HaloBandFade.Weight(970, 1000, 0, 60),
            12);

        Assert.Equal(1.0, HaloBandFade.Weight(500, 1000, 0, 60), 12);
    }

    [Fact]
    public void ANonPositiveFadeLengthStillTerminates()
    {
        Assert.Equal(0.0, HaloBandFade.Weight(0, 0, 100, 0), 12);
        Assert.Equal(1.0, HaloBandFade.Weight(50, 0, 100, 0), 12);
        Assert.Equal(0.0, HaloBandFade.Weight(0, 0, 100, -10), 12);
    }

    [Fact]
    public void CombineTakesTheMaximumSoCornersCannotDoubleUp()
    {
        Assert.Equal(0.5, HaloBandFade.Combine(0.5, 0.5), 12);
        Assert.Equal(0.8, HaloBandFade.Combine(0.8, 0.3), 12);
        Assert.Equal(0.8, HaloBandFade.Combine(0.3, 0.8), 12);
        Assert.True(HaloBandFade.Combine(0.5, 0.5) < 0.5 + 0.5);
    }

    [Fact]
    public void CombineClampsBothInputsIntoTheUnitRange()
    {
        Assert.Equal(1.0, HaloBandFade.Combine(2.0, 0.4), 12);
        Assert.Equal(0.4, HaloBandFade.Combine(-3.0, 0.4), 12);
        Assert.Equal(0.0, HaloBandFade.Combine(0.0, 0.0), 12);
    }
}
