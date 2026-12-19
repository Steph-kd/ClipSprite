using System.Runtime.InteropServices;
using ClipSprite.Platform.Windows.Clipboard;

namespace ClipSprite.Platform.Windows.Input;

/// <summary>Which window shape the Raw Input sink is attached to.</summary>
public enum RawInputWindowKind
{
    /// <summary>Message-only window (<c>HWND_MESSAGE</c>): invisible to the shell entirely.</summary>
    MessageOnly,

    /// <summary>
    /// Zero-sized, never-shown top-level window with <c>WS_EX_TOOLWINDOW</c>: not in
    /// Alt+Tab, cannot take focus, but still a real top-level window.
    /// </summary>
    HiddenTopLevel,
}

/// <summary>
/// A keyboard Raw Input sink (<c>RIDEV_INPUTSINK</c>) that keeps counting while
/// the window is not in the foreground.
/// </summary>
/// <remarks>
/// Raw Input is the spike's fallback when a global low-level hook cannot be
/// installed. It is a different mechanism: the hook sees every key before the
/// desktop does, whereas Raw Input delivers <c>WM_INPUT</c> to a registered
/// window with no injection into the input stream and no per-key cost outside
/// the message loop.
///
/// The window shape matters. <c>RIDEV_INPUTSINK</c> is documented with an
/// <c>hwndTarget</c>, and a message-only window is not guaranteed to be a valid
/// target, so the spike can build either shape and reports which one actually
/// received <c>WM_INPUT</c>.
/// </remarks>
public sealed class RawInputSource : IDisposable
{
    private readonly NativeMethods.WndProcDelegate _windowProcedure; // rooted: the window holds only a pointer
    private readonly string _className;
    private readonly IntPtr _instance;
    private readonly ManualResetEventSlim _ready = new(false);

    private uint _windowThreadId;
    private int _createdThreadId = -1;

    private bool _disposed;
    private long _wmInputCount;
    private long _keyDownCount;
    private long _keyUpCount;
    private long _ctrlCDown;
    private long _ctrlXDown;
    private bool _controlDown;

    /// <summary>Prepares the sink. The window itself is created by <see cref="RunMessageLoop"/>.</summary>
    /// <remarks>
    /// Creating a window in this constructor and calling <see cref="RunMessageLoop"/>
    /// on another thread produces a sink that never receives <c>WM_INPUT</c>: the
    /// messages are dispatched to the queue of the thread that owns the window, so
    /// the pumping thread has to be the creating thread. Construction is therefore
    /// split from window creation, exactly as <c>KeyboardHook</c> splits install
    /// from pumping.
    /// </remarks>
    public RawInputSource(RawInputWindowKind kind)
    {
        Kind = kind;
        _instance = NativeMethods.GetModuleHandle(null);
        _className = "ClipSpriteM0Raw_" + Guid.NewGuid().ToString("N");
        _windowProcedure = WindowProcedure;
    }

    /// <summary>Waits until <see cref="RunMessageLoop"/> has created and registered the window.</summary>
    public bool WaitUntilReady(TimeSpan timeout) => _ready.Wait(timeout);
    /// <summary>Window shape in use.</summary>
    public RawInputWindowKind Kind { get; }

    /// <summary>Receiving window. Valid once <see cref="WaitUntilReady"/> returned true.</summary>
    public IntPtr Handle { get; private set; }

    /// <summary>Win32 error from <c>RegisterRawInputDevices</c> (0 when it succeeded).</summary>
    public int RegistrationError { get; private set; }

    /// <summary>True when the window exists and <c>RegisterRawInputDevices</c> succeeded.</summary>
    public bool IsRegistered => IsReady && RegistrationError == 0;

    /// <summary>True once <see cref="RunMessageLoop"/> has created the window.</summary>
    public bool IsReady { get; private set; }

    /// <summary><c>WM_INPUT</c> messages received.</summary>
    public long WmInputCount => Interlocked.Read(ref _wmInputCount);

    /// <summary>Keyboard key-down records decoded.</summary>
    public long KeyDownCount => Interlocked.Read(ref _keyDownCount);

    /// <summary>Keyboard key-up records decoded.</summary>
    public long KeyUpCount => Interlocked.Read(ref _keyUpCount);

    /// <summary>Ctrl+C chords observed through Raw Input.</summary>
    public long CtrlCCount => Interlocked.Read(ref _ctrlCDown);

    /// <summary>Ctrl+X chords observed through Raw Input.</summary>
    public long CtrlXCount => Interlocked.Read(ref _ctrlXDown);

    /// <summary>
    /// Creates the window, registers for keyboard Raw Input and then blocks,
    /// dispatching messages, until <see cref="RequestStop"/>. Must run on the
    /// thread that is to own the window.
    /// </summary>
    public void RunMessageLoop()
    {
        if (!Create())
        {
            _ready.Set();
            return;
        }

        _windowThreadId = NativeMethods.GetWindowThreadProcessId(Handle, out _);
        _createdThreadId = Environment.CurrentManagedThreadId;
        _ready.Set();

        while (NativeMethods.GetMessage(out var message, IntPtr.Zero, 0, 0) > 0)
        {
            _ = NativeMethods.TranslateMessage(ref message);
            _ = NativeMethods.DispatchMessage(ref message);
        }
    }

    private bool Create()
    {
        var classNamePointer = Marshal.StringToHGlobalUni(_className);
        try
        {
            var windowClass = new NativeMethods.WNDCLASSEXW
            {
                cbSize = (uint)Marshal.SizeOf<NativeMethods.WNDCLASSEXW>(),
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_windowProcedure),
                hInstance = _instance,
                lpszClassName = classNamePointer,
            };

            if (NativeMethods.RegisterClassEx(ref windowClass) == 0)
            {
                RegistrationError = Marshal.GetLastWin32Error();
                return false;
            }

            var isMessageOnly = Kind == RawInputWindowKind.MessageOnly;
            Handle = NativeMethods.CreateWindowEx(
                isMessageOnly ? 0u : 0x00000080u,          // WS_EX_TOOLWINDOW for the hidden top-level shape
                _className,
                "ClipSprite raw input",
                isMessageOnly ? 0u : 0x80000000u,          // WS_POPUP: never shown, never activated
                0,
                0,
                0,
                0,
                isMessageOnly ? NativeMethods.HWND_MESSAGE : IntPtr.Zero,
                IntPtr.Zero,
                _instance,
                IntPtr.Zero);

            if (Handle == IntPtr.Zero)
            {
                RegistrationError = Marshal.GetLastWin32Error();
                return false;
            }
        }
        finally
        {
            Marshal.FreeHGlobal(classNamePointer);
        }

        var devices = new[]
        {
            new InputNativeMethods.RAWINPUTDEVICE
            {
                usUsagePage = InputNativeMethods.HID_USAGE_PAGE_GENERIC,
                usUsage = InputNativeMethods.HID_USAGE_GENERIC_KEYBOARD,
                dwFlags = InputNativeMethods.RIDEV_INPUTSINK,
                hwndTarget = Handle,
            },
        };

        IsReady = true;

        if (!InputNativeMethods.RegisterRawInputDevices(
                devices,
                1,
                (uint)Marshal.SizeOf<InputNativeMethods.RAWINPUTDEVICE>()))
        {
            RegistrationError = Marshal.GetLastWin32Error();
        }

        return true;
    }

    /// <summary>Posts a quit message to the window thread.</summary>
    public void RequestStop()
    {
        if (_windowThreadId != 0)
        {
            _ = NativeMethods.PostThreadMessage(_windowThreadId, NativeMethods.WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        // DestroyWindow and UnregisterClass have to run on the owning thread; when
        // Dispose is called from the caller's thread the process is already on its
        // way out, so the window is left to process teardown.
        if (Handle != IntPtr.Zero && Environment.CurrentManagedThreadId == _createdThreadId)
        {
            _ = NativeMethods.DestroyWindow(Handle);
            _ = NativeMethods.UnregisterClass(_className, _instance);
        }
    }

    private IntPtr WindowProcedure(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam)
    {
        if (message == InputNativeMethods.WM_GETOBJECT)
        {
            // This raw-input sink takes no part in UI automation: return 0 =
            // "no provider" without calling DefWindowProc, so a UIA client can
            // never re-enter this thread through a provider call (P0-B).
            return IntPtr.Zero;
        }

        if (message == InputNativeMethods.WM_INPUT)
        {
            Interlocked.Increment(ref _wmInputCount);

            // The HRAWINPUT handle is lParam; wParam only carries RIM_INPUT vs
            // RIM_INPUTSINK. Passing wParam decodes nothing and every WM_INPUT
            // looks like an empty record.
            Decode(lParam);
        }

        return NativeMethods.DefWindowProc(hWnd, message, wParam, lParam);
    }

    private void Decode(IntPtr rawInputHandle)
    {
        var data = default(InputNativeMethods.RAWINPUTKEYBOARD);
        var size = (uint)Marshal.SizeOf<InputNativeMethods.RAWINPUTKEYBOARD>();
        var headerSize = (uint)Marshal.SizeOf<InputNativeMethods.RAWINPUTHEADER>();

        var copied = InputNativeMethods.GetRawInputData(rawInputHandle, InputNativeMethods.RID_INPUT, ref data, ref size, headerSize);

        // GetRawInputData returns the number of bytes copied, or -1 / 0 on error.
        if (copied == unchecked((uint)-1) || copied == 0)
        {
            return;
        }

        var virtualKey = data.Keyboard.VKey;
        var isBreak = (data.Keyboard.Flags & InputNativeMethods.RI_KEY_BREAK) != 0;

        if (isBreak)
        {
            Interlocked.Increment(ref _keyUpCount);

            if (virtualKey is 0x11 or 0xA2 or 0xA3)
            {
                _controlDown = false;
            }

            return;
        }

        Interlocked.Increment(ref _keyDownCount);

        if (virtualKey is 0x11 or 0xA2 or 0xA3)
        {
            _controlDown = true;
            return;
        }

        if (!_controlDown)
        {
            return;
        }

        if (virtualKey == 0x43)
        {
            Interlocked.Increment(ref _ctrlCDown);
        }
        else if (virtualKey == 0x58)
        {
            Interlocked.Increment(ref _ctrlXDown);
        }
    }
}
