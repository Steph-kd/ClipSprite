using System.Runtime.InteropServices;
using ClipSprite.Platform.Windows.Clipboard;

namespace ClipSprite.Platform.Windows.Input;

/// <summary>
/// A <c>WH_MOUSE_LL</c> hook that remembers when the user last made a plain
/// left click, so a copy made with the mouse (context-menu Copy, a toolbar
/// button, a web page's copy button) can be told apart from a clipboard change
/// nobody asked for.
/// </summary>
/// <remarks>
/// <para>
/// The callback does the least a hook can: read two ints and a flag, update a
/// few fields, call the next hook. Mouse moves - by far the most frequent
/// message - return before touching anything. It never swallows an event.
/// </para>
/// <para>
/// Install it on the thread that pumps messages, like
/// <see cref="KeyboardHook"/>. A refusal is not fatal: no click evidence simply
/// means mouse-made copies stay silent.
/// </para>
/// </remarks>
public sealed class MouseClickHook : IDisposable
{
    /// <summary><c>WH_MOUSE_LL</c>.</summary>
    public const int WH_MOUSE_LL = 14;

    private const uint WM_LBUTTONDOWN = 0x0201;
    private const uint WM_LBUTTONUP = 0x0202;

    /// <summary><c>LLMHF_INJECTED</c>: the event came from <c>SendInput</c>.</summary>
    private const int LLMHF_INJECTED = 0x00000001;

    private readonly InputNativeMethods.HookProcDelegate _hookProcedure; // rooted: the OS keeps only the address
    private readonly ClickGestureTracker _tracker = new();

    private IntPtr _hookHandle;
    private long _lastCleanClickTickMs;
    private bool _disposed;

    /// <summary>Creates a hook; nothing is installed until <see cref="TryInstall"/>.</summary>
    public MouseClickHook()
    {
        _hookProcedure = HookProcedure;
    }

    /// <summary>True once the hook is installed.</summary>
    public bool IsInstalled => _hookHandle != IntPtr.Zero;

    /// <summary>Win32 error of the last failed install (0 when it succeeded).</summary>
    public int InstallError { get; private set; }

    /// <summary>
    /// <see cref="Environment.TickCount64"/> of the last real clean single left
    /// click, or 0 when there has been none since install.
    /// </summary>
    public long LastCleanClickTickMs => Interlocked.Read(ref _lastCleanClickTickMs);

    /// <summary>Installs the hook. Returns false (with <see cref="InstallError"/>) on refusal.</summary>
    public bool TryInstall()
    {
        _hookHandle = InputNativeMethods.SetWindowsHookExW(
            WH_MOUSE_LL,
            _hookProcedure,
            NativeMethods.GetModuleHandle(null),
            0);

        if (_hookHandle == IntPtr.Zero)
        {
            InstallError = Marshal.GetLastWin32Error();
            return false;
        }

        return true;
    }

    /// <summary>Unhooks. Safe to call from any thread, and more than once.</summary>
    public void Uninstall()
    {
        var handle = Interlocked.Exchange(ref _hookHandle, IntPtr.Zero);
        if (handle != IntPtr.Zero)
        {
            _ = InputNativeMethods.UnhookWindowsHookEx(handle);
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
        Uninstall();
    }

    private IntPtr HookProcedure(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            var message = (uint)wParam;
            if (message is WM_LBUTTONDOWN or WM_LBUTTONUP)
            {
                try
                {
                    // MSLLHOOKSTRUCT: POINT pt (x @0, y @4), mouseData @8, flags @12.
                    var flags = Marshal.ReadInt32(lParam, 12);
                    if ((flags & LLMHF_INJECTED) == 0)
                    {
                        var x = Marshal.ReadInt32(lParam, 0);
                        var y = Marshal.ReadInt32(lParam, 4);
                        var now = Environment.TickCount64;

                        if (message == WM_LBUTTONDOWN)
                        {
                            _tracker.OnDown(x, y, now);
                        }
                        else if (_tracker.OnUp(x, y, now))
                        {
                            Interlocked.Exchange(ref _lastCleanClickTickMs, now);
                        }
                    }
                }
                catch
                {
                    // A hook procedure must never throw into the OS.
                }
            }
        }

        return InputNativeMethods.CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
    }
}
