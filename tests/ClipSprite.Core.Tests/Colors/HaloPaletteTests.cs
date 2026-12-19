using ClipSprite.Core.Colors;
using Xunit;

namespace ClipSprite.Core.Tests.Colors;

/// <summary>
/// The five fixed halo slots: positional, forgiving on parse, and alpha-blind
/// when compared with the live colour. An empty or invalid segment means the
/// slot is unassigned (null), never "use the default colour for this slot".
/// </summary>
public class HaloPaletteTests
{
    [Fact]
    public void SlotCountIsFive()
    {
        Assert.Equal(5, HaloPalette.SlotCount);
        Assert.Equal(5, HaloPalette.DefaultColors.Count);
    }

    [Fact]
    public void ParseNull_ReturnsFiveNulls()
    {
        var slots = HaloPalette.Parse(null);

        Assert.Equal(5, slots.Count);
        Assert.All(slots, Assert.Null);
    }

    [Fact]
    public void ParseEmpty_ReturnsFiveNulls()
    {
        Assert.Equal(5, HaloPalette.Parse(string.Empty).Count);
        Assert.All(HaloPalette.Parse(string.Empty), Assert.Null);
    }

    [Fact]
    public void ParseKeepsSlotPositionsAndLeavesGapsUnassigned()
    {
        var slots = HaloPalette.Parse("#118AB2||#EF476F||");

        Assert.Equal(5, slots.Count);
        Assert.Equal("#118AB2", slots[0]);
        Assert.Null(slots[1]);
        Assert.Equal("#EF476F", slots[2]);
        Assert.Null(slots[3]);
        Assert.Null(slots[4]);
    }

    [Fact]
    public void ParsePadsAShortPaletteWithNulls()
    {
        var slots = HaloPalette.Parse("#111111");

        Assert.Equal("#111111", slots[0]);
        Assert.All(slots.Skip(1), Assert.Null);
    }

    [Fact]
    public void ParseIgnoresSegmentsBeyondFive()
    {
        var slots = HaloPalette.Parse("#111111|#222222|#333333|#444444|#555555|#666666|#777777");

        Assert.Equal(5, slots.Count);
        Assert.Equal("#555555", slots[4]);
    }

    [Fact]
    public void ParseLeavesAnInvalidColourUnassigned()
    {
        var slots = HaloPalette.Parse("#GGGGGG|not-a-colour|#118AB2");

        Assert.Null(slots[0]);
        Assert.Null(slots[1]);
        Assert.Equal("#118AB2", slots[2]);
    }

    [Fact]
    public void ParseNormalizesCaseAndTheLeadingHash()
    {
        Assert.Equal("#118ab2", HaloPalette.Parse("#118AB2")[0]!.ToLowerInvariant());
        Assert.Equal("#118AB2", HaloPalette.Parse("118ab2")[0]);
    }

    [Fact]
    public void ParseIgnoresSurroundingWhitespace()
    {
        Assert.Equal("#118AB2", HaloPalette.Parse("  #118AB2  ")[0]);
    }

    [Fact]
    public void FormatAlwaysWritesFiveSegments()
    {
        var text = HaloPalette.Format(["#111111"]);

        Assert.Equal(5, text.Split('|').Length);
        Assert.Equal("#111111||||", text);
    }

    [Fact]
    public void FormatWritesAnEmptySegmentForAnUnassignedSlot()
    {
        var text = HaloPalette.Format([null, "#222222", null, null, null]);

        Assert.Equal("|#222222|||", text);
        Assert.Null(HaloPalette.Parse(text)[0]);
        Assert.Equal("#222222", HaloPalette.Parse(text)[1]);
    }

    [Fact]
    public void FormatRejectsNull()
    {
        Assert.Throws<ArgumentNullException>(() => HaloPalette.Format(null!));
    }

    [Fact]
    public void SetReplacesOnlyTheRequestedSlot()
    {
        var before = HaloPalette.Format(HaloPalette.DefaultColors);
        var after = HaloPalette.Set(before, 3, "#123456");

        var slots = HaloPalette.Parse(after);
        Assert.Equal("#123456", slots[3]);
        Assert.Equal(HaloPalette.DefaultColors[0], slots[0]);
        Assert.Equal(HaloPalette.DefaultColors[2], slots[2]);
        Assert.Equal(HaloPalette.DefaultColors[4], slots[4]);
    }

    [Fact]
    public void SetOnAnEmptyPaletteAssignsOnlyTheTargetSlot()
    {
        var slots = HaloPalette.Parse(HaloPalette.Set(string.Empty, 0, "#123456"));

        Assert.Equal("#123456", slots[0]);
        Assert.All(slots.Skip(1), Assert.Null);
    }

    [Fact]
    public void SetOutOfRange_ReturnsTheTextUnchanged()
    {
        const string text = "#111111|#222222|#333333|#444444|#555555";

        Assert.Equal(text, HaloPalette.Set(text, -1, "#123456"));
        Assert.Equal(text, HaloPalette.Set(text, HaloPalette.SlotCount, "#123456"));
    }

    [Fact]
    public void SetInvalidColour_ReturnsTheTextUnchanged()
    {
        const string text = "#111111|#222222|#333333|#444444|#555555";

        Assert.Equal(text, HaloPalette.Set(text, 2, "GGGGGG"));
    }

    [Fact]
    public void MatchesIgnoresAlpha()
    {
        Assert.True(HaloPalette.Matches(0xCCFF7A59, 0xFFFF7A59));
        Assert.True(HaloPalette.Matches(0xFFFF7A59, 0xCCFF7A59));
        Assert.True(HaloPalette.Matches(0xFFFF7A59, 0xFFFF7A59));
    }

    [Fact]
    public void MatchesStillTellsDifferentRgbApart()
    {
        Assert.False(HaloPalette.Matches(0xFFFF7A59, 0xFF118AB2));
    }

    [Fact]
    public void MatchesTreatsAnUnassignedSlotAsNoMatch()
    {
        Assert.False(HaloPalette.Matches(0, 0xFFFF7A59));
    }
}
