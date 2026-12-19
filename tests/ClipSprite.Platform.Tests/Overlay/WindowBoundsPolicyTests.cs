using ClipSprite.Core.Halo;
using ClipSprite.Platform.Windows.Overlay;
using Xunit;

namespace ClipSprite.Platform.Tests.Overlay;

/// <summary>
/// A foreground window only carries a halo when it is real content: visible,
/// not minimised, not ClipSprite itself, not the shell, and large enough to
/// have an edge worth drawing.
/// </summary>
public class WindowBoundsPolicyTests
{
    private static readonly PixelRect Notepad = new(200, 120, 900, 640);

    [Fact]
    public void AnOrdinaryVisibleWindowIsEligible()
    {
        Assert.True(WindowBoundsPolicy.IsEligible(Notepad, false, true, false, "Notepad"));
        Assert.Null(WindowBoundsPolicy.RejectionReason(Notepad, false, true, false, "Notepad"));
    }

    [Fact]
    public void AMinimizedWindowIsRejected()
    {
        Assert.Equal(
            "minimized",
            WindowBoundsPolicy.RejectionReason(Notepad, true, true, false, "Notepad"));
    }

    [Fact]
    public void AnInvisibleWindowIsRejected()
    {
        Assert.Equal(
            "invisible",
            WindowBoundsPolicy.RejectionReason(Notepad, false, false, false, "Notepad"));
    }

    [Fact]
    public void ClipspriteItselfIsRejected()
    {
        Assert.Equal(
            "same-process",
            WindowBoundsPolicy.RejectionReason(Notepad, false, true, true, "HwndWrapper"));
    }

    [Theory]
    [InlineData("Progman")]
    [InlineData("WorkerW")]
    [InlineData("Shell_TrayWnd")]
    public void ShellWindowsAreRejectedByClass(string className)
    {
        var reason = WindowBoundsPolicy.RejectionReason(Notepad, false, true, false, className);

        Assert.Equal("shell-class:" + className, reason);
    }

    [Fact]
    public void ShellClassMatchingIgnoresCase()
    {
        Assert.Equal(
            "shell-class:progman",
            WindowBoundsPolicy.RejectionReason(Notepad, false, true, false, "progman"));
    }

    [Fact]
    public void ATooNarrowWindowIsRejected()
    {
        Assert.Equal(
            "too-small",
            WindowBoundsPolicy.RejectionReason(new PixelRect(0, 0, 119, 400), false, true, false, "App"));
    }

    [Fact]
    public void ATooShortWindowIsRejected()
    {
        Assert.Equal(
            "too-small",
            WindowBoundsPolicy.RejectionReason(new PixelRect(0, 0, 400, 79), false, true, false, "App"));
    }

    [Fact]
    public void TheSmallestEligibleSizeIsExactlyTheMinimum()
    {
        var bounds = new PixelRect(0, 0, WindowBoundsPolicy.MinimumWidthPx, WindowBoundsPolicy.MinimumHeightPx);

        Assert.True(WindowBoundsPolicy.IsEligible(bounds, false, true, false, "App"));
    }

    [Fact]
    public void AnEmptyRectIsRejected()
    {
        Assert.Equal(
            "too-small",
            WindowBoundsPolicy.RejectionReason(default, false, true, false, "App"));
    }

    [Fact]
    public void NegativeCoordinatesDoNotDisqualifyAWindow()
    {
        var bounds = new PixelRect(-1600, -200, 900, 640);

        Assert.True(WindowBoundsPolicy.IsEligible(bounds, false, true, false, "App"));
    }

    [Fact]
    public void AMissingClassNameStillAllowsAHalo()
    {
        Assert.True(WindowBoundsPolicy.IsEligible(Notepad, false, true, false, null));
    }
}
