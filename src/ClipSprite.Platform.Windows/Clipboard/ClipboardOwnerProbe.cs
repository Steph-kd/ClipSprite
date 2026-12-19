using System.Diagnostics;
using System.Runtime.InteropServices;
using ClipSprite.Core.Clipboard;

namespace ClipSprite.Platform.Windows.Clipboard;

/// <summary>
/// Describes the process behind one clipboard change: image name, owning
/// window class, the format list and whether that process also owns the
/// foreground window.
/// </summary>
/// <remarks>
/// <para>
/// This is the A0 evidence instrument (task M2-4A step 1). It reads metadata
/// only - it never opens a clipboard handle on the payload and never copies
/// text - so an owner line can be written to the log even for content the
/// privacy gate would refuse.
/// </para>
/// <para>
/// Every member swallows its own failure. A probe that throws would turn a
/// diagnostic into a capture defect, and the owner pid is frequently a process
/// that has already exited (a copy from a dialog that closed).
/// </para>
/// </remarks>
public sealed class ClipboardOwnerProbe : IClipboardOwnerProbe
{
    /// <summary>Formats listed per line before the rest are summarised as <c>+N more</c>.</summary>
    public const int MaxFormatsListed = 32;

    private const int MaxClassNameChars = 64;

    /// <inheritdoc />
    public ClipboardOwnerSnapshot Inspect(int ownerProcessId)
    {
        var foregroundOwns = ForegroundOwns(ownerProcessId);

        return new ClipboardOwnerSnapshot(
            ProcessNameOf(ownerProcessId),
            WindowClassOfClipboardOwner(),
            FormatsWhileOpen(),
            foregroundOwns);
    }

    /// <summary>
    /// True when <paramref name="processId"/> owns the foreground window. Used
    /// by the loose intent mode; a bare desktop (no foreground window) answers
    /// false.
    /// </summary>
    public static bool ForegroundOwns(int processId)
    {
        if (processId <= 0)
        {
            return false;
        }

        try
        {
            var foreground = Overlay.OverlayNativeMethods.GetForegroundWindow();
            if (foreground == IntPtr.Zero)
            {
                return false;
            }

            _ = GetWindowThreadProcessId(foreground, out var foregroundProcessId);
            return foregroundProcessId == unchecked((uint)processId);
        }
        catch
        {
            return false;
        }
    }

    private static string ProcessNameOf(int processId)
    {
        if (processId <= 0)
        {
            return "unknown";
        }

        try
        {
            using var process = Process.GetProcessById(processId);
            var name = process.ProcessName;
            return string.IsNullOrEmpty(name) ? "unknown" : name;
        }
        catch
        {
            // Exited between the copy and this call, or protected: the pid is
            // still worth logging, the name is not obtainable.
            return "unknown";
        }
    }

    private static string WindowClassOfClipboardOwner()
    {
        try
        {
            var owner = NativeMethods.GetClipboardOwner();
            if (owner == IntPtr.Zero)
            {
                // No owner window: the clipboard was set without one (or the
                // process has gone). Not an error.
                return string.Empty;
            }

            var buffer = new char[MaxClassNameChars + 1];
            var length = GetClassName(owner, buffer, MaxClassNameChars);
            return length > 0 ? new string(buffer, 0, length) : string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static string FormatsWhileOpen()
    {
        var opened = false;
        try
        {
            opened = NativeMethods.OpenClipboard(IntPtr.Zero);
            if (!opened)
            {
                return "unavailable";
            }

            return DescribeFormats(ClipboardFormats.EnumerateNamesWhileOpen());
        }
        catch
        {
            return "unavailable";
        }
        finally
        {
            if (opened)
            {
                _ = NativeMethods.CloseClipboard();
            }
        }
    }

    /// <summary>
    /// The format list as one log field: names joined by <c>,</c>, an empty list
    /// as <c>empty</c>, and anything past <see cref="MaxFormatsListed"/>
    /// summarised as <c>+N more</c> so one busy clipboard cannot write a
    /// kilobyte-long line.
    /// </summary>
    public static string DescribeFormats(IReadOnlyList<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);

        if (names.Count == 0)
        {
            return "empty";
        }

        if (names.Count <= MaxFormatsListed)
        {
            return string.Join(',', names);
        }

        var extra = names.Count - MaxFormatsListed;
        return string.Join(',', names.Take(MaxFormatsListed))
            + ",+" + extra.ToString(System.Globalization.CultureInfo.InvariantCulture) + " more";
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int GetClassName(IntPtr hWnd, [Out] char[] className, int maxCount);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);
}
