using ClipSprite.Core.Colors;
using Xunit;

namespace ClipSprite.Core.Tests.Colors;

/// <summary>
/// The property the owner actually cares about: a slot keeps its position no
/// matter which order the user edits the five dots in, and a round trip through
/// the settings string never reshuffles or re-cases a colour.
/// </summary>
public class HaloPaletteStabilityTests
{
    private static readonly string[] Edits = ["#123456", "#ABCDEF", "#0F0F0F", "#FFFFFF", "#00FF7F"];

    [Fact]
    public void EditingTheSameSlotsInAnyOrderEndsWithTheSamePalette()
    {
        // Three different click orders over the same five slot/colour pairs.
        int[][] orders =
        [
            [0, 1, 2, 3, 4],
            [4, 2, 0, 3, 1],
            [2, 3, 1, 4, 0],
        ];

        var results = new List<string>();
        foreach (var order in orders)
        {
            var text = HaloPalette.Format(HaloPalette.DefaultColors);
            foreach (var slot in order)
            {
                text = HaloPalette.Set(text, slot, Edits[slot]);
            }

            results.Add(text);
        }

        Assert.Equal(results[0], results[1]);
        Assert.Equal(results[1], results[2]);
        Assert.Equal(Edits, HaloPalette.Parse(results[0]));
    }

    [Fact]
    public void EditingOneSlotLeavesTheOtherFourExactlyAsTheyWere()
    {
        var before = HaloPalette.Parse(HaloPalette.Format(HaloPalette.DefaultColors));

        for (var slot = 0; slot < HaloPalette.SlotCount; slot++)
        {
            var after = HaloPalette.Parse(HaloPalette.Set(HaloPalette.Format(before), slot, "#123456"));

            for (var other = 0; other < HaloPalette.SlotCount; other++)
            {
                Assert.Equal(
                    other == slot ? "#123456" : before[other],
                    after[other]);
            }
        }
    }

    [Fact]
    public void FormatAndParseRoundTripsStably()
    {
        var once = HaloPalette.Format(HaloPalette.Parse("#111111|#222222|#333333|#444444|#555555"));
        var twice = HaloPalette.Format(HaloPalette.Parse(once));

        Assert.Equal(once, twice);
    }

    [Fact]
    public void FormatOfTheDefaultsParsesBackToTheDefaults()
    {
        Assert.Equal(HaloPalette.DefaultColors, HaloPalette.Parse(HaloPalette.Format(HaloPalette.DefaultColors)));
    }

    [Fact]
    public void ParseDropsTheAlphaFromAnEightDigitColour()
    {
        Assert.Equal("#FF7A59", HaloPalette.Parse("#80FF7A59")[0]);
    }

    [Fact]
    public void ParseOfOnlySeparatorsLeavesEverySlotUnassigned()
    {
        Assert.All(HaloPalette.Parse("||||"), Assert.Null);
    }

    [Fact]
    public void SetAcceptsLowercaseAndSurroundingWhitespace()
    {
        var slots = HaloPalette.Parse(HaloPalette.Set(string.Empty, 2, "  118ab2  "));

        Assert.Equal("#118AB2", slots[2]);
    }

    [Fact]
    public void SettingTheSameSlotTwiceKeepsTheLastColour()
    {
        var text = HaloPalette.Set(HaloPalette.Set(string.Empty, 1, "#111111"), 1, "#222222");

        Assert.Equal("#222222", HaloPalette.Parse(text)[1]);
        Assert.Null(HaloPalette.Parse(text)[0]);
    }

    [Fact]
    public void SetRejectsAnEmptyColour()
    {
        const string text = "#111111|#222222|#333333|#444444|#555555";

        Assert.Equal(text, HaloPalette.Set(text, 0, string.Empty));
    }

    [Fact]
    public void FormatKeepsFiveDistinctCustomColours()
    {
        var text = HaloPalette.Format(Edits);

        Assert.Equal(Edits, HaloPalette.Parse(text));
    }

    [Fact]
    public void ParseIsNotAffectedByATrailingSeparator()
    {
        var slots = HaloPalette.Parse("#111111|#222222|#333333|#444444|#555555|");

        Assert.Equal("#555555", slots[4]);
        Assert.Equal(5, slots.Count);
    }

    [Fact]
    public void MatchesAgreesWithTheSlotTheUserClicked()
    {
        // The live colour may carry the picker's alpha; the ring must still light up.
        var text = HaloPalette.Set(string.Empty, 3, "#118AB2");
        var slot = HaloPalette.Parse(text)[3];

        Assert.True(HexColor.TryParse(slot, out var slotArgb));
        Assert.True(HaloPalette.Matches(slotArgb, 0x33118AB2));
    }
}
