using ClipSprite.Platform.Windows.Input;
using Xunit;

namespace ClipSprite.Platform.Tests;

/// <summary>The pure halves of the hooks: which keys are copy chords, and which clicks are clicks.</summary>
public sealed class IntentEvidenceTests
{
    private const ushort C = 0x43;
    private const ushort V = 0x56;
    private const ushort X = 0x58;
    private const ushort Insert = 0x2D;
    private const ushort Delete = 0x2E;

    // --- chords -----------------------------------------------------------

    [Theory]
    [InlineData(C, true, false, false, ClipboardChordKind.Copy)]
    [InlineData(Insert, true, false, false, ClipboardChordKind.Copy)]
    [InlineData(X, true, false, false, ClipboardChordKind.Cut)]
    [InlineData(Delete, false, true, false, ClipboardChordKind.Cut)]
    [InlineData(V, true, false, false, ClipboardChordKind.Paste)]
    [InlineData(Insert, false, true, false, ClipboardChordKind.Paste)]
    [InlineData(C, true, true, false, ClipboardChordKind.Copy)] // Windows Terminal: Ctrl+Shift+C
    public void ClipboardChordsAreRecognised(ushort key, bool ctrl, bool shift, bool alt, ClipboardChordKind expected)
        => Assert.Equal(expected, ClipboardChord.Classify(key, ctrl, shift, alt));

    [Theory]
    [InlineData(C, false, false, false, false)] // a plain C is typing
    [InlineData(X, false, false, false, false)]
    [InlineData(C, true, false, true, false)]   // Ctrl+Alt+C is AltGr+C on some layouts: a character
    [InlineData(C, true, false, false, true)]   // Ctrl+Win+C is a system/voice shortcut, not a copy
    [InlineData(X, true, false, false, true)]   // Ctrl+Win+X is not a cut
    [InlineData(V, true, false, false, true)]   // Ctrl+Win+V is not a paste
    [InlineData(Delete, false, false, false, false)]
    [InlineData(Insert, false, false, false, false)]
    [InlineData(0x41, true, false, false, false)] // Ctrl+A
    public void EverythingElseIsNotAClipboardChord(ushort key, bool ctrl, bool shift, bool alt, bool win)
        => Assert.Equal(ClipboardChordKind.None, ClipboardChord.Classify(key, ctrl, shift, alt, win));

    // --- clicks -----------------------------------------------------------

    [Fact]
    public void APlainClickIsRecorded()
    {
        var tracker = new ClickGestureTracker();

        tracker.OnDown(100, 100, 1_000);
        Assert.True(tracker.OnUp(101, 100, 1_060));
        Assert.Equal(1_060, tracker.LastCleanClickTickMs);
    }

    [Fact]
    public void ADragSelectionIsNotAClick()
    {
        var tracker = new ClickGestureTracker();

        tracker.OnDown(100, 100, 1_000);
        Assert.False(tracker.OnUp(400, 130, 1_600));
        Assert.Equal(0, tracker.LastCleanClickTickMs);
    }

    [Fact]
    public void ADoubleClickWordSelectionIsNotAClick()
    {
        var tracker = new ClickGestureTracker();

        tracker.OnDown(100, 100, 1_000);
        Assert.True(tracker.OnUp(100, 100, 1_050));
        tracker.OnDown(100, 100, 1_200);
        Assert.False(tracker.OnUp(100, 100, 1_250));
        Assert.Equal(1_050, tracker.LastCleanClickTickMs);
    }

    [Fact]
    public void ATripleClickParagraphSelectionIsNotAClick()
    {
        var tracker = new ClickGestureTracker();

        tracker.OnDown(100, 100, 1_000);
        tracker.OnUp(100, 100, 1_040);
        tracker.OnDown(100, 100, 1_150);
        tracker.OnUp(100, 100, 1_190);
        tracker.OnDown(101, 100, 1_300);

        Assert.False(tracker.OnUp(101, 100, 1_340));
    }

    [Fact]
    public void ASecondClickElsewhereOrLaterIsAFreshClick()
    {
        var tracker = new ClickGestureTracker();

        tracker.OnDown(100, 100, 1_000);
        tracker.OnUp(100, 100, 1_040);

        tracker.OnDown(600, 400, 1_200); // quick, but somewhere else
        Assert.True(tracker.OnUp(600, 400, 1_240));

        tracker.OnDown(600, 400, 3_000); // same spot, long after
        Assert.True(tracker.OnUp(600, 400, 3_040));
    }

    [Fact]
    public void AReleaseWithoutASeenPressIsIgnored()
    {
        var tracker = new ClickGestureTracker();

        Assert.False(tracker.OnUp(10, 10, 500));
        Assert.Equal(0, tracker.LastCleanClickTickMs);
    }
}
