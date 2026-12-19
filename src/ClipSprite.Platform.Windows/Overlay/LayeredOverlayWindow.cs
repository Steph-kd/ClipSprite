using System.Globalization;
using System.Runtime.InteropServices;
using ClipSprite.Platform.Windows.Clipboard;

namespace ClipSprite.Platform.Windows.Overlay;

/// <summary>
/// The feedback overlay: a per-pixel-alpha layered top-level window that draws
/// the halo and the sprite over whatever is on screen, without ever taking the
/// mouse or the keyboard.
/// </summary>
/// <remarks>
/// <para>
/// Three properties have to hold at once, and each is carried by a different
/// mechanism because no single one is sufficient:
/// </para>
/// <list type="bullet">
///   <item><description>
///   <b>Click-through.</b> <c>WS_EX_TRANSPARENT</c> keeps the window out of
///   mouse hit-testing, and <see cref="WindowProcedure"/> answers
///   <c>WM_NCHITTEST</c> with <c>HTTRANSPARENT</c> as well. Alpha alone would
///   not do it: a layered window is hit-tested over its whole rectangle, so the
///   glow around a selection would otherwise swallow clicks aimed at the text
///   underneath.
///   </description></item>
///   <item><description>
///   <b>No activation.</b> <c>WS_EX_NOACTIVATE</c>, plus
///   <c>WM_MOUSEACTIVATE</c> answered with <c>MA_NOACTIVATE</c>, plus every
///   position change going through <c>SetWindowPos</c> with
///   <c>SWP_NOACTIVATE</c>, plus <c>ShowWindow(SW_SHOWNOACTIVATE)</c>.
///   </description></item>
///   <item><description>
///   <b>Out of the way.</b> <c>WS_EX_TOOLWINDOW</c> keeps it out of Alt+Tab and
///   the taskbar.
///   </description></item>
/// </list>
/// <para>
/// The window is created on the thread that constructs it, and that thread must
/// pump messages for the overlay to respond (the same contract
/// <see cref="ClipboardMessageWindow"/> has). <c>SendMessage</c>-based callers
/// and the tests do not need a pump for a direct <c>WM_NCHITTEST</c>.
/// </para>
/// </remarks>
public sealed class LayeredOverlayWindow : IDisposable
{
    private readonly string _className;
    private readonly NativeMethods.WndProcDelegate _windowProcedure; // rooted: the window holds only a pointer
    private readonly IntPtr _instance;
    private readonly ushort _classAtom;
    private bool _disposed;

    private IntPtr _dibSection;
    private IntPtr _dibBits;
    private IntPtr _memoryDc;
    private IntPtr _previousBitmap;
    private int _surfaceWidth;
    private int _surfaceHeight;

    /// <summary>
    /// Creates the overlay window, hidden.
    /// </summary>
    /// <param name="windowName">Diagnostic window title; never shown to the user.</param>
    public LayeredOverlayWindow(string? windowName = null)
    {
        _instance = NativeMethods.GetModuleHandle(null);
        _className = "ClipSpriteFeedback_" + Guid.NewGuid().ToString("N");
        _windowProcedure = WindowProcedure;

        var classNamePointer = Marshal.StringToHGlobalUni(_className);
        try
        {
            var windowClass = new NativeMethods.WNDCLASSEXW
            {
                cbSize = (uint)Marshal.SizeOf<NativeMethods.WNDCLASSEXW>(),
                style = 0,
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_windowProcedure),
                hInstance = _instance,
                lpszClassName = classNamePointer,
            };

            _classAtom = NativeMethods.RegisterClassEx(ref windowClass);
            if (_classAtom == 0)
            {
                throw new InvalidOperationException(
                    "RegisterClassEx failed with error " + LastError());
            }

            // No parent HWND and no HWND_MESSAGE: this one is a real top-level
            // window, it just never activates and never takes the mouse.

            // Task M2-4I-R1 B-1: CreateWindowEx bakes the calling thread's DPI
            // awareness context into the window. On an unaware host (the test
            // process) a 125% display scale then reads back 0.8× virtualised
            // coordinates from GetWindowRect, which is why the placement and
            // client-area tests saw 144/180 and 112/140. Switch this thread to
            // PerMonitorV2 just for the creation call and restore afterwards;
            // RegisterClassEx above stays outside on purpose (the window class
            // must not carry a DPI context of its own).
            var previousContext = OverlayNativeMethods.SetThreadDpiAwarenessContext(
                OverlayNativeMethods.PerMonitorAwarenessV2);
            try
            {
                Handle = NativeMethods.CreateWindowEx(
                    OverlayNativeMethods.FeedbackExtendedStyle,
                    _className,
                    windowName ?? "ClipSprite feedback",
                    OverlayNativeMethods.WS_POPUP,
                    0,
                    0,
                    0,
                    0,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    _instance,
                    IntPtr.Zero);

                if (Handle == IntPtr.Zero)
                {
                    throw new InvalidOperationException(
                        "CreateWindowEx(overlay) failed with error " + LastError());
                }
            }
            finally
            {
                _ = OverlayNativeMethods.SetThreadDpiAwarenessContext(previousContext);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(classNamePointer);
        }
    }

    /// <summary>Window handle.</summary>
    public IntPtr Handle { get; }

    /// <summary>True while the window is actually shown.</summary>
    public bool IsVisible =>
        !_disposed && Handle != IntPtr.Zero && OverlayNativeMethods.IsWindowVisible(Handle);

    /// <summary>The rectangle the overlay currently occupies, in physical pixels.</summary>
    public PhysicalRect Bounds { get; private set; }

    /// <summary>
    /// How many times the window has been asked where a point belongs. The
    /// click-through test reads this to prove the message really arrives and is
    /// really answered with <c>HTTRANSPARENT</c>.
    /// </summary>
    public int HitTestCount { get; private set; }

    /// <summary>The extended styles the window actually ended up with.</summary>
    public uint ActualExtendedStyle =>
        _disposed || Handle == IntPtr.Zero
            ? 0
            : unchecked((uint)OverlayNativeMethods.GetWindowLongPtr(Handle, OverlayNativeMethods.GWL_EXSTYLE).ToInt64());

    /// <summary>
    /// Uploads one BGRA (premultiplied) frame and shows the window at
    /// <paramref name="bounds"/>.
    /// </summary>
    /// <param name="bounds">Target rectangle in physical screen pixels.</param>
    /// <param name="bgraPremultiplied">
    /// Top-down, 32-bit BGRA, alpha premultiplied — the layout
    /// <c>SpriteRenderResult.BgraPremultiplied</c> already uses.
    /// </param>
    /// <param name="width">Frame width in pixels.</param>
    /// <param name="height">Frame height in pixels.</param>
    /// <param name="opacity">
    /// Whole-window constant alpha, 0..1. Out-of-range values are clamped;
    /// NaN reads as fully opaque.
    /// </param>
    public void Show(
        PhysicalRect bounds,
        ReadOnlySpan<byte> bgraPremultiplied,
        int width,
        int height,
        double opacity = 1.0)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bounds.Width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bounds.Height);

        var expected = checked(width * height * 4);
        if (bgraPremultiplied.Length < expected)
        {
            throw new ArgumentException(
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Frame is {0} bytes but {1}x{2} BGRA needs {3}.",
                    bgraPremultiplied.Length,
                    width,
                    height,
                    expected),
                nameof(bgraPremultiplied));
        }

        EnsureSurface(width, height);
        CopyIntoSurface(bgraPremultiplied[..expected]);
        Present(bounds, opacity);

        Bounds = bounds;
    }

    /// <summary>Hides the overlay without activating anything.</summary>
    public void Hide()
    {
        if (_disposed || Handle == IntPtr.Zero)
        {
            return;
        }

        _ = OverlayNativeMethods.ShowWindow(Handle, OverlayNativeMethods.SW_HIDE);
        _ = NativeMethods.SetWindowPos(
            Handle,
            IntPtr.Zero,
            0,
            0,
            0,
            0,
            OverlayNativeMethods.SWP_QUIET
                | OverlayNativeMethods.SWP_NOMOVE
                | OverlayNativeMethods.SWP_NOSIZE
                | OverlayNativeMethods.SWP_HIDEWINDOW);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        ReleaseSurface();

        if (Handle != IntPtr.Zero && NativeMethods.IsWindow(Handle))
        {
            _ = NativeMethods.DestroyWindow(Handle);
        }

        if (_classAtom != 0)
        {
            _ = NativeMethods.UnregisterClass(_className, _instance);
        }
    }

    private static string LastError() =>
        Marshal.GetLastWin32Error().ToString(CultureInfo.InvariantCulture);

    private void Present(PhysicalRect bounds, double opacity)
    {
        var alpha = double.IsNaN(opacity) ? 1.0 : Math.Clamp(opacity, 0.0, 1.0);

        // Task M2-4A, defect D. The manifest makes the process Per-Monitor V2,
        // so the rectangles this class receives are physical pixels on every
        // monitor. Declaring the context again for the duration of the call is
        // what keeps that true when the placement came from a thread whose
        // context someone else changed (the WPF dispatcher sets one), and it is
        // what makes UpdateLayeredWindow interpret `bounds` as physical rather
        // than virtualised coordinates.
        var previousContext = OverlayNativeMethods.SetThreadDpiAwarenessContext(
            OverlayNativeMethods.PerMonitorAwarenessV2);

        try
        {
            PresentCore(bounds, alpha);
        }
        finally
        {
            if (previousContext != IntPtr.Zero)
            {
                _ = OverlayNativeMethods.SetThreadDpiAwarenessContext(previousContext);
            }
        }

        // Read after the move, so the answer is the monitor the window is on
        // now rather than the one it started on.
        var dpi = OverlayNativeMethods.GetDpiForWindow(Handle);
        TargetDpi = dpi == 0 ? 96u : dpi;
    }

    /// <summary>
    /// The per-monitor DPI the window ended up on after the last
    /// <see cref="Show"/>. 96 until the first frame. Logged into the DPI matrix;
    /// no coordinate is scaled by it, because a Per-Monitor V2 process already
    /// receives every rectangle in physical pixels.
    /// </summary>
    public uint TargetDpi { get; private set; } = 96;

    private void PresentCore(PhysicalRect bounds, double alpha)
    {
        var screenDc = OverlayNativeMethods.GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero)
        {
            throw new InvalidOperationException("GetDC(NULL) failed with error " + LastError());
        }

        try
        {
            var destination = new OverlayNativeMethods.POINT(bounds.Left, bounds.Top);
            var size = new OverlayNativeMethods.SIZE(bounds.Width, bounds.Height);
            var source = new OverlayNativeMethods.POINT(0, 0);
            var blend = new OverlayNativeMethods.BLENDFUNCTION
            {
                BlendOp = OverlayNativeMethods.AC_SRC_OVER,
                BlendFlags = 0,
                SourceConstantAlpha = (byte)Math.Round(alpha * 255.0, MidpointRounding.AwayFromZero),
                AlphaFormat = OverlayNativeMethods.AC_SRC_ALPHA,
            };

            var updated = OverlayNativeMethods.UpdateLayeredWindow(
                Handle,
                screenDc,
                ref destination,
                ref size,
                _memoryDc,
                ref source,
                0,
                ref blend,
                OverlayNativeMethods.ULW_ALPHA);

            if (!updated)
            {
                throw new InvalidOperationException(
                    "UpdateLayeredWindow failed with error " + LastError());
            }
        }
        finally
        {
            _ = OverlayNativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
        }

        // HWND_TOPMOST, not IntPtr.Zero: the old call passed SWP_NOZORDER (inside
        // SWP_QUIET), so the window was placed and shown but never raised, and a
        // topmost window the user was copying from simply covered it.
        _ = NativeMethods.SetWindowPos(
            Handle,
            OverlayNativeMethods.HWND_TOPMOST,
            bounds.Left,
            bounds.Top,
            bounds.Width,
            bounds.Height,
            OverlayNativeMethods.SWP_NOACTIVATE | OverlayNativeMethods.SWP_SHOWWINDOW);

        _ = OverlayNativeMethods.ShowWindow(Handle, OverlayNativeMethods.SW_SHOWNOACTIVATE);
    }

    private void EnsureSurface(int width, int height)
    {
        if (_dibSection != IntPtr.Zero && _surfaceWidth == width && _surfaceHeight == height)
        {
            return;
        }

        ReleaseSurface();

        var info = new OverlayNativeMethods.BITMAPINFO
        {
            BmiHeader = new OverlayNativeMethods.BITMAPINFOHEADER
            {
                BiSize = (uint)Marshal.SizeOf<OverlayNativeMethods.BITMAPINFOHEADER>(),
                BiWidth = width,
                // Negative height asks for a top-down bitmap, so row 0 of the
                // renderer's buffer is row 0 on screen.
                BiHeight = -height,
                BiPlanes = 1,
                BiBitCount = (ushort)OverlayNativeMethods.BitsPerPixel,
                BiCompression = OverlayNativeMethods.BI_RGB,
                BiSizeImage = (uint)checked(width * height * 4),
            },
        };

        var screenDc = OverlayNativeMethods.GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero)
        {
            throw new InvalidOperationException("GetDC(NULL) failed with error " + LastError());
        }

        try
        {
            _dibSection = OverlayNativeMethods.CreateDIBSection(
                screenDc,
                ref info,
                OverlayNativeMethods.DIB_RGB_COLORS,
                out _dibBits,
                IntPtr.Zero,
                0);

            if (_dibSection == IntPtr.Zero || _dibBits == IntPtr.Zero)
            {
                _dibSection = IntPtr.Zero;
                _dibBits = IntPtr.Zero;
                throw new InvalidOperationException("CreateDIBSection failed with error " + LastError());
            }

            _memoryDc = OverlayNativeMethods.CreateCompatibleDC(screenDc);
            if (_memoryDc == IntPtr.Zero)
            {
                throw new InvalidOperationException("CreateCompatibleDC failed with error " + LastError());
            }

            _previousBitmap = OverlayNativeMethods.SelectObject(_memoryDc, _dibSection);
        }
        finally
        {
            _ = OverlayNativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
        }

        _surfaceWidth = width;
        _surfaceHeight = height;
    }

    private unsafe void CopyIntoSurface(ReadOnlySpan<byte> source)
    {
        var destination = new Span<byte>((void*)_dibBits, source.Length);
        source.CopyTo(destination);
    }

    private void ReleaseSurface()
    {
        if (_memoryDc != IntPtr.Zero)
        {
            if (_previousBitmap != IntPtr.Zero)
            {
                _ = OverlayNativeMethods.SelectObject(_memoryDc, _previousBitmap);
                _previousBitmap = IntPtr.Zero;
            }

            _ = OverlayNativeMethods.DeleteDC(_memoryDc);
            _memoryDc = IntPtr.Zero;
        }

        if (_dibSection != IntPtr.Zero)
        {
            _ = OverlayNativeMethods.DeleteObject(_dibSection);
            _dibSection = IntPtr.Zero;
            _dibBits = IntPtr.Zero;
        }

        _surfaceWidth = 0;
        _surfaceHeight = 0;
    }

    private IntPtr WindowProcedure(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam)
    {
        switch (message)
        {
            case OverlayNativeMethods.WM_GETOBJECT:
                // This overlay takes no part in UI automation: return 0 = "no
                // provider" without calling DefWindowProc, so a UIA client can
                // never re-enter this thread through a provider call (P0-B).
                return IntPtr.Zero;

            case OverlayNativeMethods.WM_NCHITTEST:
                HitTestCount++;
                // Not HTCLIENT and not HTNOWHERE: HTTRANSPARENT is the value that
                // makes Windows keep looking for a window under this point.
                return (IntPtr)OverlayNativeMethods.HTTRANSPARENT;

            case OverlayNativeMethods.WM_MOUSEACTIVATE:
                return (IntPtr)OverlayNativeMethods.MA_NOACTIVATE;

            case OverlayNativeMethods.WM_NCACTIVATE:
                // A layered tool window should never be asked to draw an active
                // frame; answering TRUE without activating keeps it inert.
                return (IntPtr)1;

            case NativeMethods.WM_CLOSE:
                _ = NativeMethods.DestroyWindow(hWnd);
                return IntPtr.Zero;

            case NativeMethods.WM_DESTROY:
                // Deliberately no PostQuitMessage: the host owns the loop and may
                // have other windows on this thread.
                return IntPtr.Zero;

            default:
                return NativeMethods.DefWindowProc(hWnd, message, wParam, lParam);
        }
    }
}
