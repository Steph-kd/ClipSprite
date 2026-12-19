using ClipSprite.Core.Colors;
using Xunit;

namespace ClipSprite.Core.Tests.Colors;

/// <summary>
/// A null slot means "unassigned": the UI draws a dashed circle and a click
/// opens the picker. It never means "fall back to the default colour".
/// </summary>
public class HaloPaletteNullTests
{
    [Theory]
    [InlineData("")]
    [InlineData("|")]
    [InlineData("||||")]
    [InlineData(" | | | | ")]
    public void AnEmptyPaletteHasFiveUnassignedSlots(string text)
    {
        var slots = HaloPalette.Parse(text);

        Assert.Equal(HaloPalette.SlotCount, slots.Count);
        Assert.All(slots, Assert.Null);
    }

    [Fact]
    public void APaletteOfOnlyInvalidSegmentsIsUnassigned()
    {
        Assert.All(HaloPalette.Parse("#GGGGGG||nope||#12345"), Assert.Null);
    }

    [Fact]
    public void APartiallyFilledPaletteKeepsOnlyTheValidSlots()
    {
        var slots = HaloPalette.Parse("|#118AB2||#EF476F|");

        Assert.Null(slots[0]);
        Assert.Equal("#118AB2", slots[1]);
        Assert.Null(slots[2]);
        Assert.Equal("#EF476F", slots[3]);
        Assert.Null(slots[4]);
    }

    [Fact]
    public void TheShippedDefaultPaletteParsesToFiveColours()
    {
        var slots = HaloPalette.Parse(HaloPalette.DefaultPalette);

        Assert.Equal(HaloPalette.DefaultColors, slots);
        Assert.All(slots, slot => Assert.NotNull(slot));
    }

    [Fact]
    public void FormatWritesEmptySegmentsForUnassignedSlots()
    {
        Assert.Equal("||||", HaloPalette.Format([null, null, null, null, null]));
    }

    [Fact]
    public void SetLeavesTheOtherUnassignedSlotsAlone()
    {
        var text = HaloPalette.Set("||||", 2, "#123456");
        var slots = HaloPalette.Parse(text);

        Assert.Null(slots[0]);
        Assert.Null(slots[1]);
        Assert.Equal("#123456", slots[2]);
        Assert.Null(slots[3]);
        Assert.Null(slots[4]);
    }

    [Fact]
    public void SetDoesNotTouchAssignedNeighbours()
    {
        var before = "#111111||#333333||#555555";
        var after = HaloPalette.Parse(HaloPalette.Set(before, 1, "#222222"));

        Assert.Equal("#111111", after[0]);
        Assert.Equal("#222222", after[1]);
        Assert.Equal("#333333", after[2]);
        Assert.Null(after[3]);
        Assert.Equal("#555555", after[4]);
    }

    [Fact]
    public void AnUnassignedSlotNeverMatchesTheLiveColour()
    {
        var slots = HaloPalette.Parse("||||");

        Assert.All(slots, slot =>
        {
            Assert.Null(slot);
            Assert.False(HaloPalette.Matches(0, 0xFFFF7A59));
        });
    }

    [Fact]
    public void NullAndEmptyParseIdentically()
    {
        Assert.Equal(HaloPalette.Parse(null), HaloPalette.Parse(string.Empty));
    }
}
