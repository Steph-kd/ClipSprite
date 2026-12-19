using ClipSprite.Core.History;
using ClipSprite.Shell.Popup;
using Xunit;

namespace ClipSprite.Shell.Tests;

/// <summary>§5.13: the clear button needs a second click, and only within 3 s.</summary>
public sealed class ClearConfirmationTests
{
    private static readonly DateTimeOffset Start = new(2026, 11, 12, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void StartsDisarmed()
    {
        var confirmation = new ClearConfirmation();

        Assert.False(confirmation.IsArmed);
        Assert.Equal("清空", confirmation.Label);
    }

    [Fact]
    public void WindowIsThreeSeconds()
    {
        Assert.Equal(TimeSpan.FromSeconds(3), ClearConfirmation.Window);
    }

    [Fact]
    public void FirstClickOnlyArms()
    {
        var confirmation = new ClearConfirmation();

        var executed = confirmation.Request(Start);

        Assert.False(executed);
        Assert.True(confirmation.IsArmed);
        Assert.Equal("确认清空", confirmation.Label);
    }

    [Fact]
    public void SecondClickInsideTheWindowExecutes()
    {
        var confirmation = new ClearConfirmation();
        confirmation.Request(Start);

        var executed = confirmation.Request(Start.AddSeconds(2.9));

        Assert.True(executed);
        Assert.False(confirmation.IsArmed);
        Assert.Equal("清空", confirmation.Label);
    }

    [Fact]
    public void TheWindowBoundaryStillExecutes()
    {
        var confirmation = new ClearConfirmation();
        confirmation.Request(Start);

        Assert.True(confirmation.Request(Start.AddSeconds(3)));
    }

    [Fact]
    public void SecondClickAfterTheWindowReArmsInsteadOfExecuting()
    {
        var confirmation = new ClearConfirmation();
        confirmation.Request(Start);

        var executed = confirmation.Request(Start.AddSeconds(4));

        Assert.False(executed);
        Assert.True(confirmation.IsArmed);
    }

    [Fact]
    public void TheFreshClickAfterExpiryStartsANewWindow()
    {
        var confirmation = new ClearConfirmation();
        confirmation.Request(Start);
        confirmation.Request(Start.AddSeconds(10));

        Assert.True(confirmation.Request(Start.AddSeconds(11)));
    }

    [Fact]
    public void DisarmPutsTheButtonBack()
    {
        var confirmation = new ClearConfirmation();
        confirmation.Request(Start);

        confirmation.Disarm();

        Assert.False(confirmation.IsArmed);
        Assert.Equal("清空", confirmation.Label);

        // A click now is a first click again, not a confirmation.
        Assert.False(confirmation.Request(Start.AddSeconds(1)));
    }

    [Fact]
    public void ExpiryIsReported()
    {
        var confirmation = new ClearConfirmation();
        confirmation.Request(Start);

        Assert.False(confirmation.HasExpired(Start.AddSeconds(2)));
        Assert.True(confirmation.HasExpired(Start.AddSeconds(3.5)));
    }

    [Fact]
    public void AnUnarmedButtonNeverExpires()
    {
        Assert.False(new ClearConfirmation().HasExpired(Start));
    }
}

/// <summary>§5.13: the per-kind type markers.</summary>
public sealed class ItemGlyphsTests
{
    [Fact]
    public void TextIsT() => Assert.Equal("T", ItemGlyphs.For(ClipItemKind.Text));

    [Fact]
    public void LinkIsTheNorthEastArrow()
    {
        Assert.Equal("↗", ItemGlyphs.For(ClipItemKind.Link));
        Assert.Equal(0x2197, char.ConvertToUtf32(ItemGlyphs.Link, 0));
    }

    [Fact]
    public void ImageIsThePictureMark() => Assert.Equal("▣", ItemGlyphs.For(ClipItemKind.Image));

    [Fact]
    public void FileListIsTheListMark() => Assert.Equal("▤", ItemGlyphs.For(ClipItemKind.FileList));

    [Fact]
    public void UnknownKindGetsAQuestionMark() => Assert.Equal("?", ItemGlyphs.For(ClipItemKind.Unknown));

    [Fact]
    public void AllFourKnownMarkersDiffer()
    {
        var glyphs = new[]
        {
            ItemGlyphs.For(ClipItemKind.Text),
            ItemGlyphs.For(ClipItemKind.Link),
            ItemGlyphs.For(ClipItemKind.Image),
            ItemGlyphs.For(ClipItemKind.FileList),
        };

        Assert.Equal(4, glyphs.Distinct().Count());
    }
}

/// <summary>§5.4: exactly one empty panel is drawn, never both.</summary>
public sealed class EmptyStatePolicyTests
{
    [Fact]
    public void RowsShownMeansNoCentrePanel()
    {
        Assert.Equal(EmptyState.None, EmptyStatePolicy.Decide(3, string.Empty));
        Assert.Equal(EmptyState.None, EmptyStatePolicy.Decide(1, "mango"));
    }

    [Fact]
    public void EmptyHistoryWithoutQueryIsTheFirstRunPanel()
    {
        Assert.Equal(EmptyState.NoHistory, EmptyStatePolicy.Decide(0, string.Empty));
        Assert.Equal(EmptyState.NoHistory, EmptyStatePolicy.Decide(0, null));
    }

    [Fact]
    public void WhitespaceIsNotAQuery()
    {
        Assert.Equal(EmptyState.NoHistory, EmptyStatePolicy.Decide(0, "   "));
    }

    [Fact]
    public void QueryWithNoHitsIsTheNoMatchPanel()
    {
        Assert.Equal(EmptyState.NoMatches, EmptyStatePolicy.Decide(0, "zzzz"));
    }

    /// <summary>
    /// The regression behind the report: both centre panels were bound to the
    /// empty row list, so a query with no hits drew the first-run text and the
    /// no-match text in the same spot and the lines overlapped.
    /// </summary>
    [Fact]
    public void TheTwoPanelsAreNeverBothSelected()
    {
        foreach (var query in new[] { string.Empty, "  ", "zzzz", "苹果" })
        {
            var state = EmptyStatePolicy.Decide(0, query);
            Assert.True(state is EmptyState.NoHistory or EmptyState.NoMatches);
            Assert.NotEqual(
                state == EmptyState.NoHistory,
                state == EmptyState.NoMatches);
        }
    }
}
