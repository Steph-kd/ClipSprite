using ClipSprite.Sprites.Render;
using Xunit;

namespace ClipSprite.Sprites.Tests.Render;

public sealed class HaloGradientTests
{
    private const uint Base = 0xFFFF7A59;

    [Fact]
    public void BuildReturnsAtLeastTwoStopsStartingAtZeroAndEndingAtOne()
    {
        var stops = HaloGradient.Build(Base, HaloGradientMode.Auto, 0, outerLight: true);

        Assert.True(stops.Count >= 2);
        Assert.Equal(0f, stops[0].Offset);
        Assert.Equal(1f, stops[^1].Offset);
    }

    [Fact]
    public void OffsetsStrictlyIncrease()
    {
        var stops = HaloGradient.Build(Base, HaloGradientMode.Manual, 0xFF118AB2, outerLight: true);

        for (var index = 1; index < stops.Count; index++)
        {
            Assert.True(stops[index].Offset > stops[index - 1].Offset);
        }
    }

    [Fact]
    public void AutoIgnoresTheManualSecondColour()
    {
        var withBlue = HaloGradient.Build(Base, HaloGradientMode.Auto, 0xFF118AB2, true);
        var withGreen = HaloGradient.Build(Base, HaloGradientMode.Auto, 0xFF06D6A0, true);

        Assert.Equal(withBlue, withGreen);
    }

    [Fact]
    public void AutoStartsFromTheBaseColour()
    {
        var stops = HaloGradient.Build(Base, HaloGradientMode.Auto, 0, outerLight: true);

        Assert.Equal(Base, stops[0].Argb);
    }

    [Fact]
    public void AutoBrightensTheOuterEnd()
    {
        var stops = HaloGradient.Build(0xFF118AB2, HaloGradientMode.Auto, 0, outerLight: true);
        var first = stops[0].Argb;
        var last = stops[^1].Argb;

        Assert.True(Luma(last) > Luma(first), "the derived outer colour should be lighter");
    }

    [Fact]
    public void ManualUsesTheChosenSecondColourAtTheOuterEnd()
    {
        var stops = HaloGradient.Build(Base, HaloGradientMode.Manual, 0xFF118AB2, outerLight: true);

        Assert.Equal(0xFF118AB2u, stops[^1].Argb);
        Assert.Equal(Base, stops[0].Argb);
    }

    [Fact]
    public void OuterLightFalsePutsTheSecondColourInside()
    {
        var stops = HaloGradient.Build(Base, HaloGradientMode.Manual, 0xFF118AB2, outerLight: false);

        Assert.Equal(0xFF118AB2u, stops[0].Argb);
        Assert.Equal(Base, stops[^1].Argb);
        Assert.True(stops.Count >= 2);
    }

    [Fact]
    public void EveryStopKeepsTheBaseAlpha()
    {
        foreach (var stop in HaloGradient.Build(0x80FF7A59, HaloGradientMode.Auto, 0, true))
        {
            Assert.Equal(0x80u, stop.Argb >> 24);
        }
    }

    [Fact]
    public void DeriveSecondRaisesValueAndLowersSaturation()
    {
        var derived = HaloGradient.DeriveSecond(0xFF118AB2);

        var source = ClipSprite.Core.Colors.HsvColor.FromArgb(0xFF118AB2);
        var result = ClipSprite.Core.Colors.HsvColor.FromArgb(derived);

        Assert.True(result.V > source.V);
        Assert.True(result.S < source.S);
        Assert.Equal(0xFFu, derived >> 24);
    }

    [Fact]
    public void DeriveSecondOnWhiteStaysWhite()
    {
        Assert.Equal(0xFFFFFFFFu, HaloGradient.DeriveSecond(0xFFFFFFFF));
    }

    private static double Luma(uint argb)
        => (0.2126 * ((argb >> 16) & 0xFF)) + (0.7152 * ((argb >> 8) & 0xFF)) + (0.0722 * (argb & 0xFF));
}
