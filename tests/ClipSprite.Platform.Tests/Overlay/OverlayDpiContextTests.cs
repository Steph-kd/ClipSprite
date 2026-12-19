using System;
using System.Runtime.InteropServices;
using System.Threading;
using ClipSprite.Core.Sprites;
using ClipSprite.Platform.Windows.Overlay;
using Xunit;
using Xunit.Abstractions;

namespace ClipSprite.Platform.Tests.Overlay;

/// <summary>
/// Task M2-4I-R1 B-1: CreateWindowEx bakes the calling thread's DPI awareness
/// into the window, so the constructor must wrap the creation call in a
/// PerMonitorV2 context and restore afterwards.
/// </summary>
public sealed class OverlayDpiContextTests
{
    private const int ThresholdPixels = 1;

    private static IntPtr DpiUnawareContext => new(-2);   // DPI_AWARENESS_CONTEXT_UNAWARE

    private readonly ITestOutputHelper _output;

    public OverlayDpiContextTests(ITestOutputHelper output) => _output = output;

    [Fact]
    public void CreatingTheOverlayOnAnUnawareThreadStillUsesPhysicalPixels()
    {
        var result = RunOnDedicatedThread(() =>
        {
            // The thread declares itself DPI-unaware: exactly the state a test
            // host (or any unaware process) used to hand the constructor.
            _ = OverlayNativeMethods.SetThreadDpiAwarenessContext(DpiUnawareContext);
            try
            {
                var window = new LayeredOverlayWindow();
                try
                {
                    window.Show(new PhysicalRect(0, 0, 180, 100), TransparentFrame(180, 100), 180, 100);

                    // While this thread is still unaware, GetWindowRect would
                    // virtualise; restore first so the read is physical.
                    _ = OverlayNativeMethods.SetThreadDpiAwarenessContext(
                        OverlayNativeMethods.PerMonitorAwarenessV2);

                    Assert.True(OverlayNativeMethods.GetWindowRect(window.Handle, out var rect));
                    Assert.InRange(rect.Right - rect.Left, 180 - ThresholdPixels, 180 + ThresholdPixels);
                    Assert.InRange(rect.Bottom - rect.Top, 100 - ThresholdPixels, 100 + ThresholdPixels);
                    Assert.InRange(rect.Left, 0 - ThresholdPixels, 0 + ThresholdPixels);
                    Assert.InRange(rect.Top, 0 - ThresholdPixels, 0 + ThresholdPixels);
                    return true;
                }
                finally
                {
                    window.Dispose();
                }
            }
            finally
            {
                _ = OverlayNativeMethods.SetThreadDpiAwarenessContext(
                    OverlayNativeMethods.PerMonitorAwarenessV2);
            }
        });

        Assert.True(result);
    }

    [Fact]
    public void TheOverlayConstructorRestoresTheThreadDpiContext()
    {
        var before = OverlayNativeMethods.GetThreadDpiAwarenessContext();
        var window = new LayeredOverlayWindow();
        try
        {
            var after = OverlayNativeMethods.GetThreadDpiAwarenessContext();
            Assert.True(
                OverlayNativeMethods.AreDpiAwarenessContextsEqual(before, after),
                "the constructor must not permanently change the calling thread's DPI context");
        }
        finally
        {
            window.Dispose();
        }
    }

    /// <summary>
    /// B-9 (M2-4I-R2): independent of the machine's display scale, the window
    /// the constructor creates must carry the PerMonitorV2 awareness context.
    /// This is what the earlier "125% green" claim was missing: a context check
    /// does not need a particular dpi to be meaningful.
    /// </summary>
    [Fact]
    public void TheOverlayWindowIsCreatedInThePerMonitorV2Context()
    {
        var window = new LayeredOverlayWindow();
        try
        {
            var windowContext = OverlayNativeMethods.GetWindowDpiAwarenessContext(window.Handle);
            var matches = OverlayNativeMethods.AreDpiAwarenessContextsEqual(
                windowContext, OverlayNativeMethods.PerMonitorAwarenessV2);

            _output.WriteLine(FormattableString.Invariant(
                $"dpi-context: system={GetDpiForSystem()} window={(matches ? 1 : 0)}"));

            Assert.True(
                matches,
                "CreateWindowEx must run in a PerMonitorV2 thread context; the window reports " +
                windowContext);
        }
        finally
        {
            window.Dispose();
        }
    }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForSystem();

    /// <summary>
    /// The DPI context is thread state: the unaware thread must be a dedicated
    /// one, not the xunit worker that runs every other test.
    /// </summary>
    private static bool RunOnDedicatedThread(Func<bool> body)
    {
        var ok = false;
        var failure = (Exception?)null;
        var thread = new Thread(() =>
        {
            try
            {
                ok = body();
            }
            catch (Exception error)
            {
                failure = error;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null)
        {
            throw failure;
        }

        return ok;
    }

    private static byte[] TransparentFrame(int width, int height) => new byte[width * height * 4];
}
