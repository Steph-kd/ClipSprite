using System.Runtime.InteropServices;
using System.Threading;

namespace ClipSprite.Platform.Windows.Clipboard;

/// <summary>
/// A message-only window (HWND_MESSAGE parent) that receives
/// <c>WM_CLIPBOARDUPDATE</c> after <c>AddClipboardFormatListener</c>.
/// </summary>
/// <remarks>
/// Message-only means: never visible, never in Alt+Tab, never activated, and it
/// does not appear to the user at all - which is what a clipboard listener must
/// be. The window is created on the thread that constructs the object; that
/// thread must run <see cref="RunMessageLoop"/> for notifications to arrive.
/// The window procedure does the absolute minimum: it raises
/// <see cref="ClipboardUpdate"/> and lets the subscriber decide what to do.
/// </remarks>
public sealed class ClipboardMessageWindow : IDisposable
{
    private readonly string _className;
    private readonly NativeMethods.WndProcDelegate _windowProcedure; // rooted: the window holds only a pointer
    private readonly IntPtr _classAtom;
    private readonly IntPtr _instance;
    private bool _disposed;

    public ClipboardMessageWindow(string? windowName = null)
    {
        _instance = NativeMethods.GetModuleHandle(null);
        _className = "ClipSpriteM0Msg_" + Guid.NewGuid().ToString("N");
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

            var atom = NativeMethods.RegisterClassEx(ref windowClass);
            if (atom == 0)
            {
                throw new InvalidOperationException(
                    "RegisterClassEx failed with error " + Marshal.GetLastWin32Error().ToString(System.Globalization.CultureInfo.InvariantCulture));
            }

            _classAtom = (IntPtr)atom;

            Handle = NativeMethods.CreateWindowEx(
                0,
                _className,
                windowName ?? "ClipSprite M0",
                0,
                0,
                0,
                0,
                0,
                NativeMethods.HWND_MESSAGE,
                IntPtr.Zero,
                _instance,
                IntPtr.Zero);

            if (Handle == IntPtr.Zero)
            {
                throw new InvalidOperationException(
                    "CreateWindowEx(HWND_MESSAGE) failed with error " + Marshal.GetLastWin32Error().ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
        }
        finally
        {
            Marshal.FreeHGlobal(classNamePointer);
        }

        ThreadId = NativeMethods.GetWindowThreadProcessId(Handle, out var processId);
        ProcessId = processId;
    }

    /// <summary>Window handle.</summary>
    public IntPtr Handle { get; }

    /// <summary>Thread that owns the window (the one that must pump messages).</summary>
    public uint ThreadId { get; }

    /// <summary>Owning process id.</summary>
    public uint ProcessId { get; }

    /// <summary>True while the underlying window still exists.</summary>
    public bool IsAlive => !_disposed && Handle != IntPtr.Zero && NativeMethods.IsWindow(Handle);

    /// <summary>Raised on the pumping thread for every <c>WM_CLIPBOARDUPDATE</c>.</summary>
    public event Action? ClipboardUpdate;

    /// <summary>
    /// Dispatches messages until <see cref="RequestStop"/> (or another
    /// <c>WM_QUIT</c> for this thread) arrives. Blocks.
    /// </summary>
    public void RunMessageLoop()
    {
        while (NativeMethods.GetMessage(out var message, IntPtr.Zero, 0, 0) > 0)
        {
            _ = NativeMethods.TranslateMessage(ref message);
            _ = NativeMethods.DispatchMessage(ref message);
        }
    }

    /// <summary>Asks the message loop to exit. Safe to call from another thread.</summary>
    public void RequestStop()
    {
        if (Handle != IntPtr.Zero)
        {
            _ = NativeMethods.PostMessage(Handle, NativeMethods.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
        }
    }

    private IntPtr WindowProcedure(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam)
    {
        if (message == NativeMethods.WM_GETOBJECT)
        {
            // This invisible window takes no part in UI automation: return 0 =
            // "no provider" without calling DefWindowProc, so a UIA client can
            // never re-enter this thread through a provider call (P0-B).
            return IntPtr.Zero;
        }

        if (message == NativeMethods.WM_CLIPBOARDUPDATE)
        {
            ClipboardUpdate?.Invoke();
            return IntPtr.Zero;
        }

        if (message == NativeMethods.WM_CLOSE)
        {
            _ = NativeMethods.DestroyWindow(hWnd);
            return IntPtr.Zero;
        }

        if (message == NativeMethods.WM_DESTROY)
        {
            NativeMethods.PostQuitMessage(0);
            return IntPtr.Zero;
        }

        return NativeMethods.DefWindowProc(hWnd, message, wParam, lParam);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        if (Handle != IntPtr.Zero && NativeMethods.IsWindow(Handle))
        {
            _ = NativeMethods.DestroyWindow(Handle);
        }

        if (_classAtom != IntPtr.Zero)
        {
            _ = NativeMethods.UnregisterClass(_className, _instance);
        }
    }
}
