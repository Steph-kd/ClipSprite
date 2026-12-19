using ClipSprite.Platform.Windows.Clipboard;
using ClipSprite.Platform.Windows.Overlay;
using Xunit;

namespace ClipSprite.Platform.Tests.Overlay;

/// <summary>
/// Exercises a real overlay window. These are not geometry tests dressed up:
/// the window is created, asked, and torn down for real, because the two
/// properties that matter (click-through and no focus steal) only exist as
/// behaviour of a live HWND.
/// </summary>
public sealed class LayeredOverlayWindowTests
{
    private static byte[] TransparentFrame(int width, int height) => new byte[width * height * 4];

    [Fact]
    public void TheWindowIsCreatedWithEveryRequiredExtendedStyle()
    {
        using var window = new LayeredOverlayWindow();

        Assert.NotEqual(IntPtr.Zero, window.Handle);

        var style = window.ActualExtendedStyle;

        Assert.Equal(
            OverlayNativeMethods.FeedbackExtendedStyle,
            style & OverlayNativeMethods.FeedbackExtendedStyle);

        // Spelled out one by one so a failure names the bit that went missing.
        Assert.Equal(OverlayNativeMethods.WS_EX_LAYERED, style & OverlayNativeMethods.WS_EX_LAYERED);
        Assert.Equal(OverlayNativeMethods.WS_EX_TRANSPARENT, style & OverlayNativeMethods.WS_EX_TRANSPARENT);
        Assert.Equal(OverlayNativeMethods.WS_EX_NOACTIVATE, style & OverlayNativeMethods.WS_EX_NOACTIVATE);
        Assert.Equal(OverlayNativeMethods.WS_EX_TOOLWINDOW, style & OverlayNativeMethods.WS_EX_TOOLWINDOW);
    }

    [Fact]
    public void TheOverlayIsHiddenUntilItIsShown()
    {
        using var window = new LayeredOverlayWindow();

        Assert.False(window.IsVisible);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(160, 120)]
    [InlineData(319, 239)]
    public void EveryPointOnTheOverlayAnswersHitTestWithHtTransparent(int x, int y)
    {
        using var window = new LayeredOverlayWindow();
        window.Show(new PhysicalRect(0, 0, 320, 240), TransparentFrame(320, 240), 320, 240);

        var lParam = (y << 16) | (x & 0xFFFF);
        var answer = NativeMethods.SendMessagePtr(
            window.Handle,
            OverlayNativeMethods.WM_NCHITTEST,
            IntPtr.Zero,
            lParam);

        Assert.Equal((IntPtr)OverlayNativeMethods.HTTRANSPARENT, answer);
        Assert.True(window.HitTestCount > 0);
    }

    [Fact]
    public void ShowingTheOverlayDoesNotStealTheForeground()
    {
        using var window = new LayeredOverlayWindow();

        var before = OverlayNativeMethods.GetForegroundWindow();
        window.Show(new PhysicalRect(100, 100, 64, 64), TransparentFrame(64, 64), 64, 64);
        var after = OverlayNativeMethods.GetForegroundWindow();

        Assert.Equal(before, after);
        Assert.True(window.IsVisible);
    }

    [Fact]
    public void HideTakesItOffScreenWithoutActivatingAnything()
    {
        using var window = new LayeredOverlayWindow();
        window.Show(new PhysicalRect(100, 100, 64, 64), TransparentFrame(64, 64), 64, 64);

        var before = OverlayNativeMethods.GetForegroundWindow();
        window.Hide();

        Assert.False(window.IsVisible);
        Assert.Equal(before, OverlayNativeMethods.GetForegroundWindow());
    }

    [Fact]
    public void TheWindowIsPlacedExactlyWhereItWasAskedToBe()
    {
        using var window = new LayeredOverlayWindow();
        var bounds = new PhysicalRect(180, 260, 320, 240);

        window.Show(bounds, TransparentFrame(320, 240), 320, 240);

        Assert.Equal(bounds, window.Bounds);
        Assert.True(OverlayNativeMethods.GetWindowRect(window.Handle, out var actual));
        Assert.Equal(bounds.Left, actual.Left);
        Assert.Equal(bounds.Top, actual.Top);
        Assert.Equal(bounds.Right, actual.Right);
        Assert.Equal(bounds.Bottom, actual.Bottom);
    }

    [Fact]
    public void ASurfaceIsRebuiltWhenTheFrameSizeChanges()
    {
        using var window = new LayeredOverlayWindow();

        window.Show(new PhysicalRect(0, 0, 64, 64), TransparentFrame(64, 64), 64, 64);
        window.Show(new PhysicalRect(0, 0, 128, 96), TransparentFrame(128, 96), 128, 96);

        Assert.Equal(new PhysicalRect(0, 0, 128, 96), window.Bounds);
        Assert.True(window.IsVisible);
    }

    [Fact]
    public void AFrameThatIsTooSmallForItsSizeIsRejected()
    {
        using var window = new LayeredOverlayWindow();

        Assert.Throws<ArgumentException>(() =>
            window.Show(new PhysicalRect(0, 0, 8, 8), TransparentFrame(4, 4), 8, 8));
    }

    [Theory]
    [InlineData(0, 8)]
    [InlineData(8, 0)]
    [InlineData(-1, 8)]
    public void ADegenerateFrameSizeIsRejected(int width, int height)
    {
        using var window = new LayeredOverlayWindow();

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            window.Show(new PhysicalRect(0, 0, 8, 8), TransparentFrame(Math.Abs(width), Math.Abs(height)), width, height));
    }

    [Fact]
    public void DisposeIsIdempotentAndLeavesNoWindowBehind()
    {
        var window = new LayeredOverlayWindow();
        var handle = window.Handle;

        window.Dispose();
        window.Dispose();

        Assert.False(NativeMethods.IsWindow(handle));
    }

    [Fact]
    public void AWindowIsStillHiddenAfterShowingThenDisposing()
    {
        var window = new LayeredOverlayWindow();
        window.Show(new PhysicalRect(10, 10, 32, 32), TransparentFrame(32, 32), 32, 32);
        var handle = window.Handle;

        window.Dispose();

        Assert.False(NativeMethods.IsWindow(handle));
    }
}
