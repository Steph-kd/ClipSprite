using ClipSprite.Platform.Windows.Input;
using Xunit;

namespace ClipSprite.Platform.Tests;

/// <summary>
/// The Raw Input sink creates its window on the thread that pumps messages. Doing
/// it in the constructor and pumping elsewhere looks correct and silently receives
/// nothing, which is exactly the bug these tests pin down.
/// </summary>
public sealed class RawInputSourceTests
{
    [Fact]
    public void Constructor_DoesNotCreateTheWindow()
    {
        using var source = new RawInputSource(RawInputWindowKind.MessageOnly);

        Assert.False(source.IsReady);
        Assert.Equal(IntPtr.Zero, source.Handle);
        Assert.False(source.IsRegistered);
    }

    [Fact]
    public void Constructor_CountersStartAtZero()
    {
        using var source = new RawInputSource(RawInputWindowKind.HiddenTopLevel);

        Assert.Equal(0, source.WmInputCount);
        Assert.Equal(0, source.KeyDownCount);
        Assert.Equal(0, source.KeyUpCount);
        Assert.Equal(0, source.CtrlCCount);
        Assert.Equal(0, source.CtrlXCount);
    }

    [Fact]
    public void WaitUntilReady_TimesOutWhileTheLoopIsNotRunning()
    {
        using var source = new RawInputSource(RawInputWindowKind.MessageOnly);

        Assert.False(source.WaitUntilReady(TimeSpan.FromMilliseconds(50)));
    }

    [Fact]
    public void Constructor_KeepsTheRequestedWindowKind()
    {
        using var messageOnly = new RawInputSource(RawInputWindowKind.MessageOnly);
        using var topLevel = new RawInputSource(RawInputWindowKind.HiddenTopLevel);

        Assert.Equal(RawInputWindowKind.MessageOnly, messageOnly.Kind);
        Assert.Equal(RawInputWindowKind.HiddenTopLevel, topLevel.Kind);
    }

    [Fact]
    public void Dispose_IsIdempotent()
    {
        var source = new RawInputSource(RawInputWindowKind.MessageOnly);

        source.Dispose();
        source.Dispose();
    }
}
