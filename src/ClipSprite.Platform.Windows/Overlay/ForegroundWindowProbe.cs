using System.Runtime.InteropServices;
using ClipSprite.Core.Halo;

namespace ClipSprite.Platform.Windows.Overlay;

/// <summary>Everything the window-halo policy needs to know about one window.</summary>
/// <param name="Bounds">Outer visible frame in physical pixels, or empty.</param>
/// <param name="IsMinimized">The window is minimised.</param>
/// <param name="IsVisible">The window is visible.</param>
/// <param name="IsSameProcess">The window belongs to ClipSprite.</param>
/// <param name="ClassName">Win32 class name, empty when it could not be read.</param>
/// <param name="Source"><c>dwm</c>, <c>win32</c>, or <c>rejected:&lt;reason&gt;</c>.</param>
public readonly record struct WindowDescription(
    PixelRect Bounds,
    bool IsMinimized,
    bool IsVisible,
    bool IsSameProcess,
    string ClassName,
    string Source);

/// <summary>
/// Reads the foreground window's visible frame, preferring the DWM's extended
/// frame bounds so the invisible resize border is not included.
/// </summary>
public static class ForegroundWindowProbe
{
    private const int DwmwaExtendedFrameBounds = 9;

    /// <summary>The source token when the DWM answered.</summary>
    public const string DwmSource = "dwm";

    /// <summary>The source token when only <c>GetWindowRect</c> answered.</summary>
    public const string Win32Source = "win32";

    /// <summary>
    /// Reads the foreground window's bounds.
    /// </summary>
    /// <param name="ignoredHwnd">
    /// Accepted for the task book's signature but deliberately ignored: the
    /// foreground window is read at the instant of the call, not the handle a
    /// caller captured earlier.
    /// </param>
    public static bool TryGetBounds(IntPtr ignoredHwnd, out PixelRect bounds, out string source)
    {
        _ = ignoredHwnd;
        var description = Describe();
        bounds = description.Bounds;
        source = description.Source;
        return !bounds.IsEmpty && !source.StartsWith("rejected:", StringComparison.Ordinal);
    }

    /// <summary>Reads the foreground window, including the policy inputs.</summary>
    public static WindowDescription Describe()
    {
        var handle = GetForegroundWindow();
        if (handle == IntPtr.Zero)
        {
            return new WindowDescription(default, false, false, false, string.Empty, "rejected:null-hwnd");
        }

        var isMinimized = IsIconic(handle);
        var isVisible = IsWindowVisible(handle);
        var className = ReadClassName(handle);

        GetWindowThreadProcessId(handle, out var processId);
        var isSameProcess = processId == GetCurrentProcessId();

        var fromDwm = TryGetDwmBounds(handle, out var rect);
        if (fromDwm || GetWindowRect(handle, out rect))
        {
            var source = fromDwm ? DwmSource : Win32Source;
            var width = rect.Right - rect.Left;
            var height = rect.Bottom - rect.Top;
            if (width <= 0 || height <= 0)
            {
                return new WindowDescription(
                    default, isMinimized, isVisible, isSameProcess, className, "rejected:empty-bounds");
            }

            return new WindowDescription(
                new PixelRect(rect.Left, rect.Top, width, height),
                isMinimized,
                isVisible,
                isSameProcess,
                className,
                source);
        }

        return new WindowDescription(
            default, isMinimized, isVisible, isSameProcess, className, "rejected:no-bounds");
    }

    private static bool TryGetDwmBounds(IntPtr handle, out Rect rect)
    {
        var result = DwmGetWindowAttribute(
            handle,
            DwmwaExtendedFrameBounds,
            out rect,
            Marshal.SizeOf<Rect>());

        return result == 0 && rect.Right > rect.Left && rect.Bottom > rect.Top;
    }

    private static string ReadClassName(IntPtr handle)
    {
        var buffer = new char[256];
        var length = GetClassName(handle, buffer, buffer.Length);
        return length > 0 ? new string(buffer, 0, length) : string.Empty;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hWnd, out Rect rect);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int GetClassName(IntPtr hWnd, [Out] char[] className, int maxCount);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentProcessId();

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(
        IntPtr hWnd,
        int attribute,
        out Rect value,
        int valueSize);
}
