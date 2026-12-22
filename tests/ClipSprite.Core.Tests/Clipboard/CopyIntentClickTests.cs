using ClipSprite.Core.Clipboard;
using Xunit;

namespace ClipSprite.Core.Tests.Clipboard;

/// <summary>
/// The mouse-made-copy evidence: a plain click, in the process that then wrote
/// the clipboard, with no paste in the way. Every leg is needed; each test
/// removes exactly one.
/// </summary>
public sealed class CopyIntentClickTests
{
    private const long Now = 10_000;

    private static CopyIntentObservation Click(
        long lastClick,
        bool foregroundOwns = true,
        bool hook = true,
        long lastPaste = 0,
        long lastCtrlC = 0) =>
        new(Now, lastCtrlC, 0, hook, foregroundOwns, lastClick, lastPaste);

    [Fact]
    public void AFreshClickInTheWritingProcessHasIntent()
    {
        var observation = Click(Now - 30);

        Assert.True(CopyIntentPolicy.HasIntent(CopyIntentMode.Strict, observation));
        Assert.Equal("mouse-click", CopyIntentPolicy.Describe(CopyIntentMode.Strict, observation));
        Assert.Equal(30, CopyIntentPolicy.AgeMs(observation));
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(699, true)]
    [InlineData(700, true)]
    [InlineData(701, false)]
    public void TheClickWindowIs700Milliseconds(long age, bool expected)
        => Assert.Equal(expected, CopyIntentPolicy.HasIntent(CopyIntentMode.Strict, Click(Now - age)));

    [Fact]
    public void AClickWithoutForegroundOwnershipHasNoIntent()
    {
        // A background tool wrote the clipboard while the user happened to click.
        var observation = Click(Now - 30, foregroundOwns: false);

        Assert.False(CopyIntentPolicy.HasIntent(CopyIntentMode.Strict, observation));
        Assert.Equal("no-intent:window-expired", CopyIntentPolicy.Describe(CopyIntentMode.Strict, observation));
    }

    [Fact]
    public void AClickWithoutAHookHasNoIntent()
        => Assert.False(CopyIntentPolicy.HasIntent(CopyIntentMode.Strict, Click(Now - 30, hook: false)));

    [Fact]
    public void NoClickAtAllHasNoIntent()
        => Assert.False(CopyIntentPolicy.HasIntent(CopyIntentMode.Strict, Click(0)));

    [Fact]
    public void AClickFromTheFutureIsIgnored()
        => Assert.False(CopyIntentPolicy.HasIntent(CopyIntentMode.Strict, Click(Now + 5)));

    [Fact]
    public void APasteJustBeforeTurnsAClickIntoAPasteRewriteNotACopy()
    {
        var observation = Click(Now - 30, lastPaste: Now - 100);

        Assert.False(CopyIntentPolicy.HasIntent(CopyIntentMode.Strict, observation));
    }

    [Fact]
    public void AnOldPasteDoesNotBlockAClick()
        => Assert.True(CopyIntentPolicy.HasIntent(CopyIntentMode.Strict, Click(Now - 30, lastPaste: Now - 900)));

    [Fact]
    public void ACopyChordStillWinsAndKeepsItsOwnReason()
    {
        var observation = Click(Now - 30, lastCtrlC: Now - 20);

        Assert.True(CopyIntentPolicy.HasIntent(CopyIntentMode.Strict, observation));
        Assert.Equal("ctrl-c", CopyIntentPolicy.Describe(CopyIntentMode.Strict, observation));
        Assert.Equal(20, CopyIntentPolicy.AgeMs(observation));
    }

    [Fact]
    public void ACopyChordIsNotBlockedByAnEarlierPaste()
    {
        // Only the click leg is vulnerable to a paste round-trip.
        var observation = Click(0, lastPaste: Now - 100, lastCtrlC: Now - 20);

        Assert.True(CopyIntentPolicy.HasIntent(CopyIntentMode.Strict, observation));
    }
}
