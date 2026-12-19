namespace ClipSprite.Platform.Windows.Overlay;

/// <summary>
/// The two fallback rectangles <c>PROJECT_PLAN 5.5</c> needs when UIA found no
/// selection: somewhere near the pointer, and the foreground window.
/// </summary>
/// <remarks>
/// These are the last resorts in the placement chain, so they are deliberately
/// dumb: no window enumeration, no heuristics about which window the user meant.
/// A wrong guess here is worse than a plainly labelled fallback, which is why
/// every caller keeps the source token that produced the rectangle.
/// </remarks>
public static class OverlayTargets
{
    /// <summary>Side of the square drawn around the pointer, in physical pixels.</summary>
    public const int CursorAnchorSizePx = 48;

    /// <summary>
    /// A small square centred on the pointer, or an empty rectangle when the
    /// pointer could not be read.
    /// </summary>
    public static PhysicalRect CursorAnchor(int sizePx = CursorAnchorSizePx)
    {
        if (sizePx <= 0 || !OverlayNativeMethods.GetCursorPos(out var point))
        {
            return default;
        }


        var half = sizePx / 2;
        return new PhysicalRect(point.X - half, point.Y - half, sizePx, sizePx);
    }

    /// <summary>
    /// The visible window under the pointer, clipped to the client area of the
    /// foreground window (task M2-4I-R1 B-7). Accepts only a rectangle that
    /// really could be a pointer-anchored element: it must intersect the
    /// client, contain the pointer itself, and stay inside half of the
    /// client's width and height - full-window and sliver rects are rejected.
    /// Null means "nothing pointer-anchored worth drawing at".
    /// </summary>
    public static PhysicalRect? PointerElement(PhysicalRect client)
    {
        if (client.IsEmpty || !OverlayNativeMethods.GetCursorPos(out var cursor))
        {
            return null;
        }

        var window = OverlayNativeMethods.WindowFromPoint(
            new OverlayNativeMethods.POINT { X = cursor.X, Y = cursor.Y });
        if (window == IntPtr.Zero || !OverlayNativeMethods.GetWindowRect(window, out var rect))
        {
            return null;
        }

        var left = Math.Max(rect.Left, client.Left);
        var top = Math.Max(rect.Top, client.Top);
        var right = Math.Min(rect.Right, client.Right);
        var bottom = Math.Min(rect.Bottom, client.Bottom);
        var width = right - left;
        var height = bottom - top;

        if (width <= 0 || height <= 0)
        {
            return null;   // must intersect the client area at all
        }

        if (cursor.X < left || cursor.X >= right || cursor.Y < top || cursor.Y >= bottom)
        {
            return null;   // must contain the pointer itself
        }

        if (width < 24 || width > client.Width / 2 || height < 16 || height > client.Height / 2)
        {
            return null;   // full-window and sliver rects are not pointer elements
        }

        return new PhysicalRect(left, top, width, height);
    }

    /// <summary>DPI of a 100% scaled monitor; the value used when none can be read.</summary>
    public const uint StandardDpi = 96;

    /// <summary>
    /// The DPI of the monitor <paramref name="hwnd"/> is on, or
    /// <see cref="StandardDpi"/> when it cannot be read.
    /// </summary>
    /// <remarks>
    /// Task M2-3-R2: UIA reports a selection rectangle in physical pixels of the
    /// monitor the window is on, and the selection's font size in points, so the
    /// two can only be compared once the DPI of that same monitor is known.
    /// </remarks>
    public static uint WindowDpi(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
        {
            return StandardDpi;
        }

        var dpi = OverlayNativeMethods.GetDpiForWindow(hwnd);
        return dpi == 0 ? StandardDpi : dpi;
    }

    /// <summary>
    /// The bounding rectangle of every monitor, in physical pixels. Its origin
    /// can be negative when a monitor sits left of or above the primary one.
    /// </summary>
    public static PhysicalRect VirtualScreen()
    {
        var left = OverlayNativeMethods.GetSystemMetrics(OverlayNativeMethods.SmXVirtualScreen);
        var top = OverlayNativeMethods.GetSystemMetrics(OverlayNativeMethods.SmYVirtualScreen);
        var width = OverlayNativeMethods.GetSystemMetrics(OverlayNativeMethods.SmCxVirtualScreen);
        var height = OverlayNativeMethods.GetSystemMetrics(OverlayNativeMethods.SmCyVirtualScreen);

        return width <= 0 || height <= 0
            ? default
            : new PhysicalRect(left, top, width, height);
    }

    /// <summary>
    /// The window's client area in screen coordinates, or an empty rectangle
    /// when the window cannot be measured.
    /// </summary>
    /// <remarks>
    /// The client area, not the frame: the frame includes the title bar and
    /// borders, so its bottom-right corner can sit under the taskbar or off the
    /// monitor. The client rectangle always ends inside visible content.
    /// </remarks>
    public static PhysicalRect ClientArea(IntPtr window)
    {
        if (window == IntPtr.Zero || !OverlayNativeMethods.GetClientRect(window, out var client))
        {
            return default;
        }

        var width = client.Right - client.Left;
        var height = client.Bottom - client.Top;
        if (width <= 0 || height <= 0)
        {
            return default;
        }

        var origin = new OverlayNativeMethods.POINT { X = client.Left, Y = client.Top };
        if (!OverlayNativeMethods.ClientToScreen(window, ref origin))
        {
            return default;
        }

        return new PhysicalRect(origin.X, origin.Y, width, height);
    }

    /// <summary>The foreground window's screen rectangle, or an empty rectangle.</summary>
    public static PhysicalRect ForegroundWindow(int widthPercent = 100, int heightPercent = 100)
    {
        var handle = OverlayNativeMethods.GetForegroundWindow();
        if (handle == IntPtr.Zero || !OverlayNativeMethods.GetWindowRect(handle, out var rect))
        {
            return default;
        }

        var width = rect.Right - rect.Left;
        var height = rect.Bottom - rect.Top;
        if (width <= 0 || height <= 0)
        {
            return default;
        }

        var scaledWidth = Math.Max(1, width * Math.Clamp(widthPercent, 1, 100) / 100);
        var scaledHeight = Math.Max(1, height * Math.Clamp(heightPercent, 1, 100) / 100);

        return new PhysicalRect(rect.Left, rect.Top, scaledWidth, scaledHeight);
    }
}
