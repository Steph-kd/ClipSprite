using System.Runtime.InteropServices;

namespace ClipSprite.Platform.Windows.Overlay;

/// <summary>
/// The Win32 surface the layered feedback overlay needs on top of
/// <see cref="Clipboard.NativeMethods"/> (which already declares the window
/// class, message loop and <c>SetWindowPos</c> entry points this file reuses).
/// </summary>
/// <remarks>
/// Same convention as the clipboard surface: <see cref="LibraryImportAttribute"/>
/// so the interop is source-generated; a plain <c>DllImport</c> would raise
/// SYSLIB1054 and, with TreatWarningsAsErrors, fail the build.
/// </remarks>
internal static partial class OverlayNativeMethods
{
    // --- Window styles -----------------------------------------------------

    internal const uint WS_POPUP = 0x80000000;

    internal const uint WS_EX_LAYERED = 0x00080000;
    internal const uint WS_EX_TRANSPARENT = 0x00000020;
    internal const uint WS_EX_NOACTIVATE = 0x08000000;
    internal const uint WS_EX_TOOLWINDOW = 0x00000080;

    /// <summary>Keeps the window above ordinary windows in the z-order.</summary>
    internal const uint WS_EX_TOPMOST = 0x00000008;

    /// <summary>
    /// The extended styles PROJECT_PLAN 5.4 requires on the feedback window.
    /// </summary>
    /// <remarks>
    /// <c>WS_EX_LAYERED</c> enables per-pixel alpha via <c>UpdateLayeredWindow</c>;
    /// <c>WS_EX_TRANSPARENT</c> keeps the window out of mouse hit-testing;
    /// <c>WS_EX_NOACTIVATE</c> stops a click from activating it;
    /// <c>WS_EX_TOOLWINDOW</c> keeps it out of Alt+Tab and the taskbar;
    /// <c>WS_EX_TOPMOST</c> keeps it in front of the window the user copied from,
    /// which may itself be always-on-top. Without that bit the feedback simply
    /// disappears behind such a window, which is what the owner kept reporting.
    /// </remarks>
    internal const uint FeedbackExtendedStyle =
        WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TOPMOST;

    /// <summary>The <c>hwndInsertAfter</c> that puts a window at the top of the z-order.</summary>
    internal static readonly IntPtr HWND_TOPMOST = new(-1);

    internal const int GWL_EXSTYLE = -20;
    internal const int GWL_STYLE = -16;

    // --- Messages ----------------------------------------------------------

    internal const uint WM_NCHITTEST = 0x0084;
    internal const uint WM_MOUSEACTIVATE = 0x0021;
    internal const uint WM_NCACTIVATE = 0x0086;

    /// <summary>
    /// Accessibility providers are requested with this message. This overlay
    /// window takes no part in UI automation, so its window procedure answers
    /// 0 ("no provider here") without consulting DefWindowProc - a UIA client
    /// that walks every window must never be able to block this thread inside
    /// a provider call (task M2-4C, P0-B).
    /// </summary>
    internal const uint WM_GETOBJECT = 0x003D;

    /// <summary>Returned by <c>WM_NCHITTEST</c> to let the click fall through.</summary>
    internal const int HTTRANSPARENT = -1;

    /// <summary>Returned by <c>WM_MOUSEACTIVATE</c> to refuse activation.</summary>
    internal const int MA_NOACTIVATE = 3;

    // --- ShowWindow / SetWindowPos ----------------------------------------

    internal const int SW_HIDE = 0;
    internal const int SW_SHOWNOACTIVATE = 4;

    internal const uint SWP_NOSIZE = 0x0001;
    internal const uint SWP_NOMOVE = 0x0002;
    internal const uint SWP_NOZORDER = 0x0004;
    internal const uint SWP_NOACTIVATE = 0x0010;
    internal const uint SWP_SHOWWINDOW = 0x0040;
    internal const uint SWP_HIDEWINDOW = 0x0080;

    /// <summary>Move/size/show without ever taking the foreground.</summary>
    internal const uint SWP_QUIET = SWP_NOACTIVATE | SWP_NOZORDER;

    // --- Layered presentation ---------------------------------------------

    internal const uint ULW_ALPHA = 0x00000002;

    internal const byte AC_SRC_OVER = 0x00;
    internal const byte AC_SRC_ALPHA = 0x01;

    // --- DIB --------------------------------------------------------------

    internal const uint DIB_RGB_COLORS = 0;
    internal const uint BI_RGB = 0;
    internal const int BitsPerPixel = 32;

    [StructLayout(LayoutKind.Sequential)]
    internal struct POINT
    {
        public int X;
        public int Y;

        internal POINT(int x, int y)
        {
            X = x;
            Y = y;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SIZE
    {
        public int Cx;
        public int Cy;

        internal SIZE(int cx, int cy)
        {
            Cx = cx;
            Cy = cy;
        }
    }

    /// <summary>BLENDFUNCTION is byte-packed, not naturally aligned.</summary>
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    internal struct BLENDFUNCTION
    {
        public byte BlendOp;
        public byte BlendFlags;
        public byte SourceConstantAlpha;
        public byte AlphaFormat;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct BITMAPINFOHEADER
    {
        public uint BiSize;
        public int BiWidth;
        public int BiHeight;
        public ushort BiPlanes;
        public ushort BiBitCount;
        public uint BiCompression;
        public uint BiSizeImage;
        public int BiXPelsPerMeter;
        public int BiYPelsPerMeter;
        public uint BiClrUsed;
        public uint BiClrImportant;
    }

    /// <summary>
    /// BITMAPINFO plus one inline palette slot (<c>bmiColors[1]</c>), which is
    /// what <c>CreateDIBSection</c> expects for a 32-bit BI_RGB bitmap.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct BITMAPINFO
    {
        public BITMAPINFOHEADER BmiHeader;
        public uint BmiColors;
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool UpdateLayeredWindow(
        IntPtr hWnd,
        IntPtr hdcDst,
        ref POINT pptDst,
        ref SIZE psize,
        IntPtr hdcSrc,
        ref POINT pptSrc,
        uint crKey,
        ref BLENDFUNCTION pblend,
        uint dwFlags);

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial IntPtr GetDC(IntPtr hWnd);

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool IsWindowVisible(IntPtr hWnd);

    /// <summary>
    /// Finds a top-level window by class name. Task M2-4F S1 uses
    /// <c>FindWindowW("Shell_TrayWnd", null)</c> to locate the taskbar and
    /// measure its rectangle from the real desktop rather than assuming one.
    /// </summary>
    [LibraryImport("user32.dll", EntryPoint = "FindWindowW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    internal static partial IntPtr FindWindow(string lpClassName, string? lpWindowName);

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial IntPtr GetForegroundWindow();

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    internal static partial IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowRect", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowRectRaw(IntPtr hWnd, out RECT lpRect);

    /// <summary>
    /// The window rectangle in physical screen pixels, regardless of the
    /// calling thread's DPI awareness context (task M2-4I-R1 B-1: a reader on
    /// an unaware thread would otherwise see the rectangle virtualised by the
    /// display scale - the very defect that made a correctly created overlay
    /// read back as 144×0.8×). Everything in this codebase treats window
    /// rectangles as physical pixels, so the read is wrapped in
    /// PerMonitorV2 the same way <see cref="SetThreadDpiAwarenessContext"/>
    /// callers already do around placement.
    /// </summary>
    internal static bool GetWindowRect(IntPtr hWnd, out RECT lpRect)
    {
        var previousContext = SetThreadDpiAwarenessContext(PerMonitorAwarenessV2);
        try
        {
            return GetWindowRectRaw(hWnd, out lpRect);
        }
        finally
        {
            if (previousContext != IntPtr.Zero)
            {
                _ = SetThreadDpiAwarenessContext(previousContext);
            }
        }
    }

    /// <summary>
    /// The window's client area in client coordinates. Task M2-4A uses it as the
    /// last-resort anchor: when the selection rectangle cannot be trusted, the
    /// sprite goes to the bottom-right of the client area rather than the
    /// screen's top-left corner. Wrapped in PerMonitorV2 for the same reason as
    /// <see cref="GetWindowRect"/> (task M2-4I-R1 B-1).
    /// </summary>
    internal static bool GetClientRect(IntPtr hWnd, out RECT lpRect)
    {
        var previousContext = SetThreadDpiAwarenessContext(PerMonitorAwarenessV2);
        try
        {
            return GetClientRectRaw(hWnd, out lpRect);
        }
        finally
        {
            if (previousContext != IntPtr.Zero)
            {
                _ = SetThreadDpiAwarenessContext(previousContext);
            }
        }
    }

    [LibraryImport("user32.dll", EntryPoint = "GetClientRect", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetClientRectRaw(IntPtr hWnd, out RECT lpRect);

    /// <summary>
    /// Turns a client-area point into a screen point, in physical pixels
    /// regardless of the calling thread's DPI awareness context (task
    /// M2-4I-R1 B-1 — same reason as <see cref="GetWindowRect"/>).
    /// </summary>
    internal static bool ClientToScreen(IntPtr hWnd, ref POINT lpPoint)
    {
        var previousContext = SetThreadDpiAwarenessContext(PerMonitorAwarenessV2);
        try
        {
            return ClientToScreenRaw(hWnd, ref lpPoint);
        }
        finally
        {
            if (previousContext != IntPtr.Zero)
            {
                _ = SetThreadDpiAwarenessContext(previousContext);
            }
        }
    }

    [LibraryImport("user32.dll", EntryPoint = "ClientToScreen", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ClientToScreenRaw(IntPtr hWnd, ref POINT lpPoint);

    [LibraryImport("user32.dll")]
    internal static partial int GetSystemMetrics(int nIndex);

    /// <summary>
    /// The DPI of the monitor a window is on. Task M2-3-R2 needs it to turn the
    /// font size the UIA provider reports into pixels; the rectangles that same
    /// provider returns are already in that DPI's pixels.
    /// </summary>
    [LibraryImport("user32.dll")]
    internal static partial uint GetDpiForWindow(IntPtr hWnd);

    /// <summary>
    /// The DPI awareness context a window was created in (B-9, M2-4I-R2). The
    /// window keeps the context of the thread that called CreateWindowEx, so
    /// comparing this against <see cref="PerMonitorAwarenessV2"/> proves the
    /// constructor wrapped creation regardless of the machine's scaling.
    /// </summary>
    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial IntPtr GetWindowDpiAwarenessContext(IntPtr hWnd);

    /// <summary>
    /// <c>DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2</c>. Not an index: the
    /// documented handle value is -4, which is why it is passed as a pointer.
    /// </summary>
    internal static readonly IntPtr PerMonitorAwarenessV2 = new(-4);

    /// <summary>
    /// Overrides the calling thread's DPI awareness for the duration of a call
    /// and returns the previous context (zero on failure). Task M2-4A: the
    /// overlay must place itself in physical pixels even if the thread inherited
    /// a virtualising context.
    /// </summary>
    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial IntPtr SetThreadDpiAwarenessContext(IntPtr dpiContext);

    /// <summary>The calling thread's current DPI awareness context.</summary>
    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial IntPtr GetThreadDpiAwarenessContext();

    /// <summary>True when two awareness-context handles mean the same thing.</summary>
    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool AreDpiAwarenessContextsEqual(IntPtr first, IntPtr second);

    internal const int SmXVirtualScreen = 76;
    internal const int SmYVirtualScreen = 77;
    internal const int SmCxVirtualScreen = 78;
    internal const int SmCyVirtualScreen = 79;

    [StructLayout(LayoutKind.Sequential)]
    internal struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [LibraryImport("gdi32.dll", SetLastError = true)]
    internal static partial IntPtr CreateCompatibleDC(IntPtr hdc);

    [LibraryImport("gdi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool DeleteDC(IntPtr hdc);

    [LibraryImport("gdi32.dll", SetLastError = true)]
    internal static partial IntPtr SelectObject(IntPtr hdc, IntPtr h);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetCursorPos(out POINT lpPoint);

    /// <summary>The window under the point (deepest visible child), or null when none.</summary>
    [LibraryImport("user32.dll")]
    internal static partial IntPtr WindowFromPoint(POINT point);

    [LibraryImport("gdi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool DeleteObject(IntPtr ho);

    [LibraryImport("gdi32.dll", SetLastError = true)]
    internal static partial IntPtr CreateDIBSection(
        IntPtr hdc,
        ref BITMAPINFO pbmi,
        uint usage,
        out IntPtr ppvBits,
        IntPtr hSection,
        uint offset);
}
