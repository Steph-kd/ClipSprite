using System.Runtime.InteropServices;

namespace ClipSprite.App.Views;

/// <summary>
/// Brings one of our own windows to the foreground.
/// </summary>
/// <remarks>
/// <para>
/// Task M2-4K-R2. A tray 退出 with unsaved settings opens
/// <see cref="UnsavedChangesDialog"/>, which is borderless and absent from the
/// taskbar. It used to be shown with <c>ShowDialog</c> alone and never became
/// the foreground window: on 2026-11-26 eight copies of it sat at 723,394
/// behind VS Code, so the Owner clicked 退出 repeatedly and could not see the
/// prompt that was refusing to exit. The prompt must be impossible to miss,
/// because it is the only thing that explains why the app did not quit.
/// </para>
/// <para>
/// Windows refuses <c>SetForegroundWindow</c> to a process that does not
/// "deserve" it, and a tray click does not count as a click on our window - the
/// foreground at that moment belongs to whatever the user was looking at.
/// Attaching to the foreground thread's input queue lifts that restriction for
/// the duration of the call; this is the same documented technique already used
/// by <c>EditTextWindow.TryActivate</c> (task M2-4A) and needs no keyboard hook.
/// </para>
/// </remarks>
internal static class ForegroundWindow
{
    private const int SwRestore = 9;
    /// <summary>
    /// Raises <paramref name="handle"/> above every other window and gives it
    /// focus. Returns false when Windows refused; callers treat that as "the
    /// prompt may be behind another app", never as a reason to skip it.
    /// </summary>
    internal static bool BringToFront(IntPtr handle)
    {
        if (handle == IntPtr.Zero)
        {
            return false;
        }

        var foreground = GetForegroundWindow();
        var foregroundThread = foreground == IntPtr.Zero ? 0 : GetWindowThreadProcessId(foreground, out _);
        var currentThread = GetCurrentThreadId();

        var attached = foregroundThread != 0 && foregroundThread != currentThread &&
                       AttachThreadInput(currentThread, foregroundThread, true);

        try
        {
            _ = ShowWindow(handle, SwRestore);
            if (!SetForegroundWindow(handle))
            {
                return false;
            }

            _ = SetFocus(handle);
            return true;
        }
        finally
        {
            if (attached)
            {
                _ = AttachThreadInput(currentThread, foregroundThread, false);
            }
        }
    }

    /// <summary>
    /// True when <paramref name="handle"/> already owns the foreground, so a
    /// repeat tray click can re-raise the open prompt without flickering it.
    /// </summary>
    internal static bool IsForeground(IntPtr handle)
    {
        var foreground = GetForegroundWindow();
        return handle != IntPtr.Zero && foreground == handle;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, [MarshalAs(UnmanagedType.Bool)] bool attach);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetFocus(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr hWnd, int command);
}
