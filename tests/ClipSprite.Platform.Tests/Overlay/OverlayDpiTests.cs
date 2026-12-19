using ClipSprite.Platform.Windows.Overlay;
using Xunit;

namespace ClipSprite.Platform.Tests.Overlay;

/// <summary>
/// Task M2-4A, defect D. Two claims are checked here: the overlay positions
/// itself with a Per-Monitor V2 awareness context, and it reports the DPI of the
/// monitor it actually landed on (which is what the DPI matrix records).
/// </summary>
public sealed class OverlayDpiTests
{
    private static byte[] TransparentFrame(int width, int height) => new byte[width * height * 4];

    [Fact]
    public void SetThreadDpiAwarenessContextAcceptsThePerMonitorV2Handle()
    {
        var previous = OverlayNativeMethods.SetThreadDpiAwarenessContext(
            OverlayNativeMethods.PerMonitorAwarenessV2);

        try
        {
            Assert.NotEqual(IntPtr.Zero, previous);

            var current = OverlayNativeMethods.GetThreadDpiAwarenessContext();
            Assert.True(
                OverlayNativeMethods.AreDpiAwarenessContextsEqual(
                    OverlayNativeMethods.PerMonitorAwarenessV2,
                    current),
                "the thread did not report the Per-Monitor V2 context it was given");
        }
        finally
        {
            if (previous != IntPtr.Zero)
            {
                _ = OverlayNativeMethods.SetThreadDpiAwarenessContext(previous);
            }
        }
    }

    [Fact]
    public void RestoringTheContextGivesBackTheOneThatWasSet()
    {
        var original = OverlayNativeMethods.GetThreadDpiAwarenessContext();
        Assert.NotEqual(IntPtr.Zero, original);

        var replaced = OverlayNativeMethods.SetThreadDpiAwarenessContext(
            OverlayNativeMethods.PerMonitorAwarenessV2);

        try
        {
            Assert.True(
                OverlayNativeMethods.AreDpiAwarenessContextsEqual(original, replaced),
                "SetThreadDpiAwarenessContext did not return the context it replaced");
        }
        finally
        {
            _ = OverlayNativeMethods.SetThreadDpiAwarenessContext(original);
        }
    }

    [Fact]
    public void TheOverlayReportsNinetySixUntilItHasBeenShown()
    {
        using var window = new LayeredOverlayWindow();

        Assert.Equal(96u, window.TargetDpi);
    }

    [Fact]
    public void TheOverlayReportsTheDpiOfTheMonitorItWasShownOn()
    {
        using var window = new LayeredOverlayWindow();
        window.Show(new PhysicalRect(100, 100, 64, 64), TransparentFrame(64, 64), 64, 64);

        // Not a hard-coded 96: whatever the platform says for this handle after
        // the move, which is the number the DPI matrix has to reproduce.
        var expected = OverlayNativeMethods.GetDpiForWindow(window.Handle);
        Assert.Equal(expected == 0 ? 96u : expected, window.TargetDpi);
        Assert.True(window.TargetDpi >= 96u);
    }

    [Fact]
    public void AWindowlessHandleHasNoClientArea()
        => Assert.True(OverlayTargets.ClientArea(IntPtr.Zero).IsEmpty);

    [Fact]
    public void TheClientAreaOfTheOverlayIsItsWholeWindow()
    {
        // A borderless popup has no non-client area, so the client rectangle is
        // the window rectangle - the property the last-resort anchor relies on.
        using var window = new LayeredOverlayWindow();
        var bounds = new PhysicalRect(140, 180, 200, 120);
        window.Show(bounds, TransparentFrame(200, 120), 200, 120);

        var client = OverlayTargets.ClientArea(window.Handle);

        Assert.False(client.IsEmpty);
        Assert.Equal(bounds.Left, client.Left);
        Assert.Equal(bounds.Top, client.Top);
        Assert.Equal(bounds.Width, client.Width);
        Assert.Equal(bounds.Height, client.Height);
    }
}
