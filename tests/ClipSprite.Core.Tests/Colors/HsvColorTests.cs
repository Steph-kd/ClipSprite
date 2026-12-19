using ClipSprite.Core.Colors;
using Xunit;

namespace ClipSprite.Core.Tests.Colors;

public class HsvColorTests
{
    [Theory]
    [InlineData(0xFFFF7A59u)]
    [InlineData(0xFF118AB2u)]
    [InlineData(0xFF06D6A0u)]
    [InlineData(0xFFFFFFFFu)]
    [InlineData(0xFF000000u)]
    [InlineData(0xFF808080u)]
    public void Argb_RoundTripsThroughHsv(uint argb)
    {
        var hsv = HsvColor.FromArgb(argb);
        var roundTripped = HsvColor.ToArgb(hsv.H, hsv.S, hsv.V);

        Assert.InRange((int)((roundTripped >> 16) & 0xFF) - (int)((argb >> 16) & 0xFF), -1, 1);
        Assert.InRange((int)((roundTripped >> 8) & 0xFF) - (int)((argb >> 8) & 0xFF), -1, 1);
        Assert.InRange((int)(roundTripped & 0xFF) - (int)(argb & 0xFF), -1, 1);
        Assert.Equal(0xFFu, roundTripped >> 24);
    }

    [Theory]
    [InlineData(0xFF808080u)]
    [InlineData(0xFF000000u)]
    [InlineData(0xFFFFFFFFu)]
    public void Gray_HasZeroSaturationAndFiniteHue(uint argb)
    {
        var hsv = HsvColor.FromArgb(argb);

        Assert.Equal(0.0, hsv.S);
        Assert.False(double.IsNaN(hsv.H));
        Assert.InRange(hsv.H, 0, 360);
    }

    [Fact]
    public void FromArgb_HueStaysInsideHalfOpenRange()
    {
        var hsv = HsvColor.FromArgb(0xFFFF0000);

        Assert.InRange(hsv.H, 0, 359.999);
        Assert.Equal(1.0, hsv.S);
        Assert.Equal(1.0, hsv.V);
    }

    [Fact]
    public void ToArgb_ClampsSaturationAndValue()
    {
        // Saturation clamps to 1, so hue 0 at full value is red.
        Assert.Equal(0xFFFF0000u, HsvColor.ToArgb(0, 5, 5));
        // Negative saturation clamps to 0, which is white at full value.
        Assert.Equal(0xFFFFFFFFu, HsvColor.ToArgb(0, -1, 1));
        Assert.Equal(0xFF000000u, HsvColor.ToArgb(0, -1, -1));
    }

    [Fact]
    public void ToArgb_WrapsHueOutsideTheRange()
    {
        Assert.Equal(HsvColor.ToArgb(0, 1, 1), HsvColor.ToArgb(360, 1, 1));
        Assert.Equal(HsvColor.ToArgb(10, 1, 1), HsvColor.ToArgb(370, 1, 1));
    }

    [Fact]
    public void FromArgb_IgnoresAlpha()
    {
        Assert.Equal(
            HsvColor.FromArgb(0xFFFF7A59),
            HsvColor.FromArgb(0x40FF7A59));
    }
}
