using System.Text.Json;
using ClipSprite.Platform.Windows.Clipboard;
using ClipSprite.Spikes.M0.Cli;

namespace ClipSprite.Spikes.M0.Roles;

/// <summary>
/// The three child processes the clipboard scenarios spawn.
/// </summary>
/// <remarks>
/// The scenarios need a second process: S4 proves that a write from another
/// process is classified as external, and S6 needs somebody to hold the
/// clipboard open. Both roles write with a NULL owner on purpose, because that
/// is what "another application" looks like to a clipboard listener, and it is
/// the harder case for the self-write guard.
///
/// Each role prints exactly one JSON line to stdout and flushes it, so the
/// parent can synchronise on it instead of sleeping.
/// </remarks>
public static class ClipboardChildRoles
{
    private static readonly JsonSerializerOptions OutputOptions = new() { WriteIndented = false };

    /// <summary>Sleeps, then writes the clipboard with a NULL owner and exits.</summary>
    public static int ForeignWriter(CommandLineOptions options)
    {
        var text = options.Get("text", "clipsprite-foreign-write");
        var delay = Math.Max(0, options.GetInt("delay-ms", 200));

        Thread.Sleep(delay);
        var result = ClipboardWriter.WriteText(text, IntPtr.Zero);

        WriteLine(new
        {
            role = "foreign-writer",
            success = result.Success,
            sequence = result.SequenceAfter,
            ownerPid = result.OwnerProcessId,
            error = result.Error,
            text,
        });

        return result.Success ? 0 : 1;
    }

    /// <summary>
    /// Writes the clipboard, reports that it did, then holds the clipboard open
    /// for the requested time so the parent's reader hits a real contention.
    /// </summary>
    public static int BusyHolder(CommandLineOptions options)
    {
        var text = options.Get("text", "clipsprite-busy");
        var holdMilliseconds = Math.Max(0, options.GetInt("hold-ms", 500));

        var result = ClipboardWriter.WriteText(text, IntPtr.Zero);

        // Tell the parent the data is in place before taking the lock: the parent
        // must start its read while we hold the clipboard, not after we release.
        WriteLine(new
        {
            role = "busy-holder",
            phase = "written",
            success = result.Success,
            sequence = result.SequenceAfter,
            error = result.Error,
            holdMs = holdMilliseconds,
        });

        var opened = ChildNativeMethods.OpenClipboard(IntPtr.Zero);
        var openError = opened ? 0 : System.Runtime.InteropServices.Marshal.GetLastWin32Error();

        // Announce the lock itself: the parent must not start reading until we
        // hold the clipboard, and it must know when the lock never happened.
        WriteLine(new
        {
            role = "busy-holder",
            phase = "holding",
            opened,
            openError,
            holdMs = holdMilliseconds,
        });

        if (opened)
        {
            Thread.Sleep(holdMilliseconds);
            ChildNativeMethods.CloseClipboard();
        }

        WriteLine(new
        {
            role = "busy-holder",
            phase = "released",
            opened,
            openError,
            holdMs = holdMilliseconds,
        });

        return opened ? 0 : 1;
    }

    private static void WriteLine(object payload)
    {
        Console.Out.WriteLine(JsonSerializer.Serialize(payload, OutputOptions));
        Console.Out.Flush();
    }
}
