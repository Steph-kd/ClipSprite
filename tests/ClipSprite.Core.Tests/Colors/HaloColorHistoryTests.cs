using ClipSprite.Core.Colors;
using Xunit;

namespace ClipSprite.Core.Tests.Colors;

public class HaloColorHistoryTests
{
    [Fact]
    public void Parse_Null_IsEmpty()
    {
        Assert.Empty(HaloColorHistory.Parse(null));
    }

    [Fact]
    public void Parse_Empty_IsEmpty()
    {
        Assert.Empty(HaloColorHistory.Parse(string.Empty));
    }

    [Fact]
    public void Parse_KeepsStoredOrder()
    {
        var colors = HaloColorHistory.Parse("#FF7A59|#118AB2");

        Assert.Equal([0xFFFF7A59u, 0xFF118AB2u], colors);
    }

    [Fact]
    public void Parse_SkipsMalformedTokensWithoutLosingTheRest()
    {
        var colors = HaloColorHistory.Parse("#GGGGGG|#118AB2|oops|#FF7A59");

        Assert.Equal([0xFF118AB2u, 0xFFFF7A59u], colors);
    }

    [Fact]
    public void Parse_StopsAtSixtyFourTokens()
    {
        var text = string.Join('|', Enumerable.Repeat("#118AB2", 100));

        Assert.Equal(64, HaloColorHistory.Parse(text).Count);
    }

    [Fact]
    public void Format_Empty_IsEmptyString()
    {
        Assert.Equal(string.Empty, HaloColorHistory.Format([]));
        Assert.Equal(string.Empty, HaloColorHistory.Format(null));
    }

    [Fact]
    public void Format_JoinsWithPipeAndUppercaseHex()
    {
        Assert.Equal("#FF7A59|#118AB2", HaloColorHistory.Format([0xFFFF7A59u, 0xFF118AB2u]));
    }

    [Fact]
    public void Push_OnEmptyHistory_ProducesOneEntry()
    {
        Assert.Equal("#118AB2", HaloColorHistory.Push(string.Empty, 0xFF118AB2));
    }

    [Fact]
    public void Push_DeduplicatesAndMovesToFrontWithoutGrowing()
    {
        var text = HaloColorHistory.Push("#FF7A59|#118AB2|#06D6A0", 0xFF118AB2);

        Assert.Equal("#118AB2|#FF7A59|#06D6A0", text);
    }

    [Fact]
    public void Push_TrimsToSixEntries()
    {
        var text = HaloColorHistory.Push(
            "#FF7A59|#118AB2|#06D6A0|#EF476F|#D16600|#808080",
            0xFF000000);

        Assert.Equal("#000000|#FF7A59|#118AB2|#06D6A0|#EF476F|#D16600", text);
    }

    [Fact]
    public void Push_ComparesTheFullArgbValue()
    {
        // Alpha is part of the identity: an 80% entry is not the same colour as
        // the opaque one, so both are kept. Format only writes RGB, which is
        // why the stored text shows the same hex twice.
        var text = HaloColorHistory.Push("#80FF7A59", 0xFFFF7A59);

        Assert.Equal(2, text.Split(HaloColorHistory.Separator).Length);
    }

    [Fact]
    public void Push_NonPositiveCapacity_ReturnsEmpty()
    {
        Assert.Equal(string.Empty, HaloColorHistory.Push("#FF7A59", 0xFF118AB2, 0));
    }

    [Fact]
    public void RoundTrip_FormatThenParse_PreservesColors()
    {
        uint[] colors = [0xFFFF7A59u, 0xFF118AB2u, 0xFF06D6A0u];

        Assert.Equal(colors, HaloColorHistory.Parse(HaloColorHistory.Format(colors)));
    }
}
