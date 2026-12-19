using System.Runtime.InteropServices;

namespace ClipSprite.App.Services;

/// <summary>
/// Gives the (windowless) process a stdout when it is started from a console.
/// </summary>
/// <remarks>
/// A <c>WinExe</c> has no console of its own, so <see cref="Console.Out"/> goes
/// nowhere and <c>--print-startup-command</c> would appear to print nothing.
/// Attaching to the parent console is the documented way to make the dry run
/// observable from a shell; when there is no parent console (Explorer launch,
/// or a host that already redirected the pipe) the attach fails harmlessly and
/// the redirect still works.
/// </remarks>
public static class ConsoleBridge
{
    private const int AttachParentProcess = -1;

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AttachConsole(int processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllocConsole();

    /// <summary>
    /// Ensures there is a console to write to. Returns true when one is
    /// available; a false result means the caller's output is unobservable and
    /// it should record that rather than claim a print happened.
    /// </summary>
    public static bool EnsureConsole()
    {
        if (AttachConsole(AttachParentProcess))
        {
            return true;
        }

        // ERROR_ACCESS_DENIED means a console is already attached.
        const int ErrorAccessDenied = 5;
        return Marshal.GetLastWin32Error() == ErrorAccessDenied;
    }
}
