using System.Runtime.InteropServices;
using ClipSprite.Platform.Windows.Clipboard;
using ClipSprite.Platform.Windows.Overlay;
using Xunit;

namespace ClipSprite.Platform.Tests.Overlay;

/// <summary>
/// Pins the topmost contract of the feedback overlay (task M2-3 §2.6 R1 / U1).
/// </summary>
/// <remarks>
/// The defect: the window was created without <c>WS_EX_TOPMOST</c> and every
/// <c>SetWindowPos</c> passed <c>SWP_NOZORDER</c>, so the halo and the sprite
/// stayed behind the window the user had just copied from. Both halves are
/// asserted here — the style bit, and the z-order after a show — because
/// fixing only one of them leaves the bug in place.
/// </remarks>
public sealed class TopmostContractTests
{
    private const uint GwHwndPrev = 3;

    [Fact]
    public void TheExtendedStyle_requests_topmost()
    {
        Assert.Equal(
            OverlayNativeMethods.WS_EX_TOPMOST,
            OverlayNativeMethods.FeedbackExtendedStyle & OverlayNativeMethods.WS_EX_TOPMOST);
    }

    [Fact]
    public void TheExtendedStyle_keeps_the_click_through_bits()
    {
        // Adding topmost must not cost the properties the overlay already had:
        // click-through, no activation, and out of the Alt-Tab list.
        Assert.Equal(
            OverlayNativeMethods.WS_EX_LAYERED
                | OverlayNativeMethods.WS_EX_TRANSPARENT
                | OverlayNativeMethods.WS_EX_NOACTIVATE
                | OverlayNativeMethods.WS_EX_TOOLWINDOW,
            OverlayNativeMethods.FeedbackExtendedStyle & ~OverlayNativeMethods.WS_EX_TOPMOST);
    }

    [Fact]
    public void HwndTopmost_is_the_sentinel_minus_one()
    {
        // Passed as hWndInsertAfter, -1 means "top of the topmost band"; 0 means
        // "no change to the z-order", which is the bug this test guards.
        Assert.Equal(new IntPtr(-1), OverlayNativeMethods.HWND_TOPMOST);
    }

    [Fact]
    public void ANewOverlayWindow_carries_the_topmost_bit()
    {
        using var window = new LayeredOverlayWindow();

        Assert.NotEqual(IntPtr.Zero, window.Handle);
        Assert.Equal(OverlayNativeMethods.WS_EX_TOPMOST, window.ActualExtendedStyle & OverlayNativeMethods.WS_EX_TOPMOST);
    }

    [Fact]
    public void TheTopmostBit_survives_presenting_a_frame()
    {
        using var window = new LayeredOverlayWindow();

        window.Show(new PhysicalRect(80, 80, 64, 64), Frame(64, 64), 64, 64);

        Assert.True(window.IsVisible);
        Assert.Equal(OverlayNativeMethods.WS_EX_TOPMOST, window.ActualExtendedStyle & OverlayNativeMethods.WS_EX_TOPMOST);
    }

    [Fact]
    public void Presenting_raises_the_window_above_a_later_topmost_window()
    {
        using var first = new LayeredOverlayWindow();
        using var second = new LayeredOverlayWindow();

        first.Show(new PhysicalRect(40, 40, 32, 32), Frame(32, 32), 32, 32);
        second.Show(new PhysicalRect(90, 90, 32, 32), Frame(32, 32), 32, 32);

        Assert.True(IsAbove(second.Handle, first.Handle), "the second window should start on top");

        // A new frame for the first window: the copy it belongs to is what the
        // user is looking at, so it has to come forward again.
        first.Show(new PhysicalRect(40, 40, 32, 32), Frame(32, 32), 32, 32);

        Assert.True(IsAbove(first.Handle, second.Handle), "presenting should raise the window again");
    }

    [Fact]
    public void HidingAndShowing_again_restores_topmost()
    {
        using var window = new LayeredOverlayWindow();

        window.Show(new PhysicalRect(10, 10, 32, 32), Frame(32, 32), 32, 32);
        window.Hide();
        Assert.False(window.IsVisible);

        window.Show(new PhysicalRect(10, 10, 32, 32), Frame(32, 32), 32, 32);

        Assert.True(window.IsVisible);
        Assert.Equal(OverlayNativeMethods.WS_EX_TOPMOST, window.ActualExtendedStyle & OverlayNativeMethods.WS_EX_TOPMOST);
    }

    [Fact]
    public void ATopmostOverlay_is_still_click_through()
    {
        using var window = new LayeredOverlayWindow();
        window.Show(new PhysicalRect(0, 0, 64, 64), Frame(64, 64), 64, 64);

        var answer = NativeMethods.SendMessagePtr(
            window.Handle,
            OverlayNativeMethods.WM_NCHITTEST,
            IntPtr.Zero,
            (20 << 16) | 20);

        Assert.Equal((IntPtr)OverlayNativeMethods.HTTRANSPARENT, answer);
    }

    private static byte[] Frame(int width, int height) => new byte[width * height * 4];

    /// <summary>
    /// True when <paramref name="candidate"/> sits earlier in the z-order than
    /// <paramref name="other"/> (walking <c>GW_HWNDPREV</c> from <paramref name="other"/>).
    /// </summary>
    private static bool IsAbove(IntPtr candidate, IntPtr other)
    {
        for (var current = GetWindow(other, GwHwndPrev); current != IntPtr.Zero; current = GetWindow(current, GwHwndPrev))
        {
            if (current == candidate)
            {
                return true;
            }
        }

        return false;
    }

#pragma warning disable SYSLIB1054 // Test-only P/Invoke; the product keeps its own declarations.
    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr GetWindow(IntPtr hWnd, uint command);
#pragma warning restore SYSLIB1054
}
