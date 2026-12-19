using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using ClipSprite.Spikes.M0.Visual.Cli;
using ClipSprite.Spikes.M0.Visual.Overlay;

namespace ClipSprite.Spikes.M0.Visual.Uia;

/// <summary>
/// A child process that owns one window and then stops pumping messages.
/// </summary>
/// <remarks>
/// <para>
/// The task book requires the 150 ms timeout to be demonstrated, not asserted.
/// A window whose thread never dispatches messages is the honest way to do
/// that: UI Automation's <c>WM_GETOBJECT</c> request has nobody to answer it,
/// so the probe's cross-process call blocks, and only the caller-side wait can
/// end it.
/// </para>
/// <para>
/// The window pumps for a short while first so it actually appears on screen;
/// then it sleeps forever. The process is killed by its parent.
/// </para>
/// </remarks>
internal static class HungWindow
{
    private const string ClassName = "ClipSpriteSpikesHungWindow";

    private static bool _classRegistered;

    internal static int Run(CommandLineOptions options)
    {
        var visibleMs = options.GetInt("visible-ms", 600);

        EnsureClass();

        var hwnd = OverlayNativeMethods.CreateWindowEx(
            0,
            ClassName,
            "ClipSprite hung window (deliberately unresponsive)",
            OverlayNativeMethods.WS_POPUP | OverlayNativeMethods.WS_VISIBLE,
            120,
            120,
            420,
            200,
            IntPtr.Zero,
            IntPtr.Zero,
            OverlayNativeMethods.GetModuleHandle(IntPtr.Zero),
            IntPtr.Zero);

        if (hwnd == IntPtr.Zero)
        {
            Console.Error.WriteLine($"hung-window: CreateWindowEx failed (error {Marshal.GetLastWin32Error()}).");
            return 1;
        }

        // The parent reads this line to learn which window to probe.
        Console.WriteLine($"hung-window hwnd={hwnd.ToInt64()}");
        Console.Out.Flush();

        OverlayNativeMethods.PumpMessages(visibleMs);

        Console.WriteLine("hung-window: message pump stopped; the window is now unresponsive");
        Console.Out.Flush();

        Thread.Sleep(Timeout.Infinite);
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam) =>
        OverlayNativeMethods.DefWindowProc(hWnd, msg, wParam, lParam);

    private static unsafe void EnsureClass()
    {
        if (_classRegistered)
        {
            return;
        }

        var brush = OverlayNativeMethods.CreateSolidBrush(0x00303030);

        fixed (char* className = ClassName)
        {
            var wc = new OverlayNativeMethods.WNDCLASSEXW
            {
                cbSize = (uint)sizeof(OverlayNativeMethods.WNDCLASSEXW),
                style = OverlayNativeMethods.CS_HREDRAW | OverlayNativeMethods.CS_VREDRAW,
                lpfnWndProc = (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, IntPtr, IntPtr>)&WndProc,
                hInstance = OverlayNativeMethods.GetModuleHandle(IntPtr.Zero),
                hbrBackground = brush,
                lpszClassName = (IntPtr)className,
            };

            if (OverlayNativeMethods.RegisterClassEx(&wc) == 0)
            {
                throw new InvalidOperationException(
                    $"RegisterClassEx failed for '{ClassName}' (Win32 error {Marshal.GetLastWin32Error()}).");
            }
        }

        _classRegistered = true;
    }
}
