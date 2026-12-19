using System.Runtime.InteropServices;
using ClipSprite.Core.Clipboard;

namespace ClipSprite.Platform.Windows.Clipboard;

/// <summary>
/// Sequence number and owner lookups, and the wiring that feeds them into
/// <see cref="SelfWriteGuard"/>.
/// </summary>
public static class ClipboardSequence
{
    /// <summary>Current clipboard sequence number (incremented by every write).</summary>
    public static uint GetSequenceNumber() => NativeMethods.GetClipboardSequenceNumber();

    /// <summary>
    /// Process id of the clipboard owner, or 0 when the owner window is NULL.
    /// </summary>
    /// <remarks>
    /// A NULL owner is what a writer that called <c>OpenClipboard(NULL)</c> leaves
    /// behind - including our own Win32 path - which is exactly why the guard
    /// cannot rely on the owner alone.
    /// </remarks>
    public static uint GetOwnerProcessId()
    {
        var owner = NativeMethods.GetClipboardOwner();
        if (owner == IntPtr.Zero)
        {
            return 0;
        }

        _ = NativeMethods.GetWindowThreadProcessId(owner, out var processId);
        return processId;
    }

    /// <summary>Creates a guard whose sequence source is the real clipboard.</summary>
    public static SelfWriteGuard CreateGuard(TimeSpan? pendingLifetime = null) =>
        new(pendingLifetime ?? SelfWriteGuard.DefaultPendingLifetime, GetSequenceNumberAsLong);

    private static long GetSequenceNumberAsLong() => GetSequenceNumber();

    /// <summary>Last Win32 error, for logs.</summary>
    public static int LastError => Marshal.GetLastWin32Error();
}
