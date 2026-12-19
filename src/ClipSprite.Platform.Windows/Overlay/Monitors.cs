using System.Runtime.InteropServices;

namespace ClipSprite.Platform.Windows.Overlay;

/// <summary>One monitor, as the platform describes it.</summary>
/// <param name="DeviceName">The GDI device name, e.g. <c>\\.\DISPLAY1</c>.</param>
/// <param name="Bounds">The whole monitor in physical pixels.</param>
/// <param name="WorkArea">The part left over for windows (taskbar excluded).</param>
/// <param name="Dpi">Effective DPI: 96 for 100%, 120 for 125%, 144 for 150%.</param>
/// <param name="IsPrimary">True for the monitor whose origin is (0,0).</param>
public readonly record struct MonitorDescription(
    string DeviceName,
    PhysicalRect Bounds,
    PhysicalRect WorkArea,
    uint Dpi,
    bool IsPrimary);

/// <summary>
/// The monitors attached right now, with their effective DPI.
/// </summary>
/// <remarks>
/// Task M2-4A step 6 needs this to state, per screen, what the overlay actually
/// measured rather than what the settings said it should. Enumeration is a
/// callback-based Win32 API, so the callback is a static method over a context
/// object - no closure is marshalled, and a monitor unplugged mid-enumeration
/// simply does not appear.
/// </remarks>
public static class Monitors
{
    private const uint MonitorInfoPrimary = 0x00000001;
    private const int MonitorDefaultToNearest = 2;
    private const int MdtEffectiveDpi = 0;

    /// <summary>
    /// Scratch list for the enumeration callback. Win32 enumerates monitors
    /// synchronously on the calling thread, so a per-thread slot is enough and
    /// nothing has to be marshalled through the callback's user-data pointer.
    /// </summary>
    [ThreadStatic]
    private static List<MonitorDescription>? _collecting;

    /// <summary>Every attached monitor, in the order the platform reports them.</summary>
    public static IReadOnlyList<MonitorDescription> All()
    {
        var found = new List<MonitorDescription>();
        var previous = _collecting;
        _collecting = found;

        try
        {
            _ = EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, Collect, IntPtr.Zero);
        }
        catch
        {
            // A machine without a usable desktop (a service session) has no
            // monitors to report; the caller decides what an empty list means.
        }
        finally
        {
            _collecting = previous;
        }

        return found;
    }

    /// <summary>The monitor a point belongs to, or a default description.</summary>
    public static MonitorDescription At(int x, int y)
    {
        try
        {
            var point = new POINT { X = x, Y = y };
            var monitor = MonitorFromPoint(point, MonitorDefaultToNearest);
            return monitor == IntPtr.Zero ? default : Describe(monitor);
        }
        catch
        {
            return default;
        }
    }

    private static bool Collect(IntPtr monitor, IntPtr hdc, ref RECT rect, IntPtr data)
    {
        try
        {
            _collecting?.Add(Describe(monitor));
        }
        catch
        {
            // A monitor that cannot be described must not abort the enumeration.
        }

        return true;
    }

    private static MonitorDescription Describe(IntPtr monitor)
    {
        var info = new MONITORINFO { CbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(monitor, ref info))
        {
            return default;
        }

        var dpi = EffectiveDpi(monitor);

        return new MonitorDescription(
            info.SzDevice ?? string.Empty,
            new PhysicalRect(
                info.RcMonitor.Left,
                info.RcMonitor.Top,
                info.RcMonitor.Right - info.RcMonitor.Left,
                info.RcMonitor.Bottom - info.RcMonitor.Top),
            new PhysicalRect(
                info.RcWork.Left,
                info.RcWork.Top,
                info.RcWork.Right - info.RcWork.Left,
                info.RcWork.Bottom - info.RcWork.Top),
            dpi,
            (info.DwFlags & MonitorInfoPrimary) != 0);
    }

    private static uint EffectiveDpi(IntPtr monitor)
    {
        try
        {
            // Shcore is present on every supported build; a failure here means
            // the process cannot ask, and 96 is the documented default.
            var result = GetDpiForMonitor(monitor, MdtEffectiveDpi, out var dpiX, out _);
            return result == 0 && dpiX >= 96 ? (uint)dpiX : 96u;
        }
        catch
        {
            return 96u;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MONITORINFO
    {
        public int CbSize;
        public RECT RcMonitor;
        public RECT RcWork;
        public uint DwFlags;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string SzDevice;
    }

    private delegate bool MonitorEnumProc(IntPtr monitor, IntPtr hdc, ref RECT rect, IntPtr data);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayMonitors(
        IntPtr hdc,
        IntPtr clip,
        MonitorEnumProc callback,
        IntPtr data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr MonitorFromPoint(POINT point, int flags);

    [DllImport("shcore.dll", SetLastError = true)]
    private static extern int GetDpiForMonitor(IntPtr monitor, int dpiType, out int dpiX, out int dpiY);
}
