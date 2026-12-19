using ClipSprite.Core.Colors;
using Xunit;

namespace ClipSprite.Core.Tests.Colors;

public class HexColorTests
{
    [Theory]
    [InlineData("FF7A59", 0xFFFF7A59u)]
    [InlineData("#FF7A59", 0xFFFF7A59u)]
    [InlineData("ff7a59", 0xFFFF7A59u)]
    [InlineData("#ff7a59", 0xFFFF7A59u)]
    [InlineData("118AB2", 0xFF118AB2u)]
    [InlineData("80FF7A59", 0x80FF7A59u)]
    [InlineData(" #118AB2 ", 0xFF118AB2u)]
    [InlineData("FFFFFFFF", 0xFFFFFFFFu)]
    [InlineData("000000", 0xFF000000u)]
    public void TryParse_AcceptsSixAndEightDigits(string text, uint expected)
    {
        Assert.True(HexColor.TryParse(text, out var argb));
        Assert.Equal(expected, argb);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("#")]
    [InlineData("12345")]
    [InlineData("1234567")]
    [InlineData("GGGGGG")]
    [InlineData("#GGGGGG")]
    [InlineData("118AB")]
    [InlineData("0x118AB2")]
    [InlineData("##118AB2")]
    public void TryParse_RejectsAnythingElse(string? text)
    {
        Assert.False(HexColor.TryParse(text, out var argb));
        Assert.Equal(0u, argb);
    }

    [Fact]
    public void ToHex_DropsAlpha()
    {
        Assert.Equal("#118AB2", HexColor.ToHex(0x80118AB2));
    }

    [Fact]
    public void ToHex_IsUpperCase()
    {
        Assert.Equal("#FF7A59", HexColor.ToHex(0xFFFF7A59));
    }

    [Fact]
    public void ToHex_KeepsLeadingZeroes()
    {
        Assert.Equal("#000000", HexColor.ToHex(0xFF000000));
    }
}
