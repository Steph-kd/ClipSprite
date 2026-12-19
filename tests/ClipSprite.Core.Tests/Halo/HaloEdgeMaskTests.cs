using ClipSprite.Core.Halo;
using Xunit;

namespace ClipSprite.Core.Tests.Halo;

/// <summary>
/// Settings keep the edge selection as a short lower-case token list so a hand
/// edited config stays readable; parsing is order-independent and forgiving.
/// </summary>
public class HaloEdgeMaskTests
{
    [Fact]
    public void AnEmptyValueMeansAllEdges()
    {
        Assert.Equal(HaloEdgeMask.All, HaloEdgeText.Parse(null));
        Assert.Equal(HaloEdgeMask.All, HaloEdgeText.Parse(string.Empty));
        Assert.Equal(HaloEdgeMask.All, HaloEdgeText.Parse("   "));
    }

    [Fact]
    public void AllParsesToEveryEdge()
    {
        Assert.Equal(HaloEdgeMask.All, HaloEdgeText.Parse("all"));
    }

    [Fact]
    public void SeveralTokensCombine()
    {
        Assert.Equal(HaloEdgeMask.Top | HaloEdgeMask.Right, HaloEdgeText.Parse("top,right"));
    }

    [Fact]
    public void ParsingIsOrderIndependentAndIgnoresWhitespaceAndCase()
    {
        Assert.Equal(
            HaloEdgeText.Parse(" TOP , Right "),
            HaloEdgeText.Parse("right,top"));
    }

    [Fact]
    public void UnknownTokensAreIgnored()
    {
        Assert.Equal(HaloEdgeMask.Bottom, HaloEdgeText.Parse("bottom,sideways"));
    }

    [Fact]
    public void AValueOfOnlyUnknownTokensFallsBackToAll()
    {
        Assert.Equal(HaloEdgeMask.All, HaloEdgeText.Parse("sideways"));
    }

    [Fact]
    public void FormatAndParseRoundTripInCanonicalOrder()
    {
        var mask = HaloEdgeMask.Bottom | HaloEdgeMask.Left;

        var text = HaloEdgeText.Format(mask);

        Assert.Equal("bottom,left", text);
        Assert.Equal(mask, HaloEdgeText.Parse(text));
    }

    [Fact]
    public void FormatWritesAllForTheFullMask()
    {
        Assert.Equal("all", HaloEdgeText.Format(HaloEdgeMask.All));
        Assert.Equal("all", HaloEdgeText.Format(HaloEdgeMask.None));
    }
}
