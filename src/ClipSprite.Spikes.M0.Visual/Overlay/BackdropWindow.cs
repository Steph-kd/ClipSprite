using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using ClipSprite.Platform.Windows.Overlay;

namespace ClipSprite.Spikes.M0.Visual.Overlay;

/// <summary>
/// An opaque, never-activated window placed underneath the overlay.
/// </summary>
/// <remarks>
/// <para>
/// It exists so the click-through test is both decisive and harmless. The task
/// book asks for a double-click at the overlay's centre and a check that the
/// foreground window does not become the overlay; clicking the user's desktop
/// would do whatever the window underneath happens to do with a double-click
/// (opening a file, for instance). Pinning our own window underneath makes the
/// click land somewhere inert, and because this window counts the mouse
/// messages it receives, "the click passed through the overlay" stops being an
/// inference and becomes a recorded delivery.
/// </para>
/// <para>
/// It is also the backdrop for the screenshot: a constant <c>#202020</c> makes
/// the halo's alpha steps legible and makes the premultiplication check
/// meaningful, instead of compositing over whatever wallpaper is set.
/// </para>
/// </remarks>
internal sealed class BackdropWindow : IDisposable
{
    private const string ClassName = "ClipSpriteSpikesBackdrop";

    /// <summary>Colour of the backdrop fill: dark grey, deliberately matte.</summary>
    internal const uint FillColorRef = 0x00202020;

    private static BackdropWindow? _instance;
    private static bool _classRegistered;
    private static IntPtr _classBrush;

    private readonly List<uint> _messages = [];
    private IntPtr _handle;

    internal BackdropWindow(PhysicalRect rect)
    {
        EnsureClass();

        // The window procedure is a static method (it must be, to be passed as
        // a native function pointer), so it reaches its instance through this
        // field. Only one backdrop exists at a time by construction.
        _instance = this;

        _handle = OverlayNativeMethods.CreateWindowEx(
            OverlayNativeMethods.WS_EX_TOPMOST | OverlayNativeMethods.WS_EX_TOOLWINDOW | OverlayNativeMethods.WS_EX_NOACTIVATE,
            ClassName,
            "ClipSprite spike backdrop",
            OverlayNativeMethods.WS_POPUP,
            rect.Left,
            rect.Top,
            rect.Width,
            rect.Height,
            IntPtr.Zero,
            IntPtr.Zero,
            OverlayNativeMethods.GetModuleHandle(IntPtr.Zero),
            IntPtr.Zero);

        if (_handle == IntPtr.Zero)
        {
            throw new InvalidOperationException(
                $"CreateWindowEx failed for the backdrop (Win32 error {Marshal.GetLastWin32Error()}).");
        }

        OverlayNativeMethods.ShowWindow(_handle, OverlayNativeMethods.SW_SHOWNOACTIVATE);
        OverlayNativeMethods.PumpMessages(60);
    }

    internal IntPtr Handle => _handle;

    /// <summary>Mouse messages the backdrop received, in order - delivery evidence.</summary>
    internal IReadOnlyList<uint> ReceivedMouseMessages => _messages;

    /// <summary>
    /// Messages received by the overlay window itself. Must stay empty: a
    /// single entry means the hit-test passthrough did not work.
    /// </summary>
    internal static int ClicksReachingOverlay { get; set; }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        var self = _instance;
        if (self is not null && hWnd == self._handle)
        {
            switch (msg)
            {
                case OverlayNativeMethods.WM_LBUTTONDOWN:
                case OverlayNativeMethods.WM_LBUTTONUP:
                case OverlayNativeMethods.WM_LBUTTONDBLCLK:
                    self._messages.Add(msg);
                    return IntPtr.Zero;
                default:
                    break;
            }
        }

        return OverlayNativeMethods.DefWindowProc(hWnd, msg, wParam, lParam);
    }

    internal void ClearMessages() => _messages.Clear();

    public void Dispose()
    {
        if (_handle != IntPtr.Zero)
        {
            OverlayNativeMethods.DestroyWindow(_handle);
            _handle = IntPtr.Zero;
        }

        if (ReferenceEquals(_instance, this))
        {
            _instance = null;
        }
    }

    private static unsafe void EnsureClass()
    {
        if (_classRegistered)
        {
            return;
        }

        _classBrush = OverlayNativeMethods.CreateSolidBrush(FillColorRef);

        fixed (char* className = ClassName)
        {
            var wc = new OverlayNativeMethods.WNDCLASSEXW
            {
                cbSize = (uint)sizeof(OverlayNativeMethods.WNDCLASSEXW),
                // CS_DBLCLKS is required for WM_LBUTTONDBLCLK to be delivered at all.
                style = OverlayNativeMethods.CS_DBLCLKS | OverlayNativeMethods.CS_HREDRAW | OverlayNativeMethods.CS_VREDRAW,
                lpfnWndProc = (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, IntPtr, IntPtr>)&WndProc,
                hInstance = OverlayNativeMethods.GetModuleHandle(IntPtr.Zero),
                hbrBackground = _classBrush,
                lpszClassName = (IntPtr)className,
            };

            var atom = OverlayNativeMethods.RegisterClassEx(&wc);
            if (atom == 0)
            {
                throw new InvalidOperationException(
                    $"RegisterClassEx failed for '{ClassName}' (Win32 error {Marshal.GetLastWin32Error()}).");
            }
        }

        _classRegistered = true;
    }
}
