using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using ClipSprite.Platform.Windows.Clipboard;
using ClipSprite.TestSupport;
using Xunit;

namespace ClipSprite.Platform.Tests.Clipboard;

/// <summary>
/// Writes a known clipboard payload for the privacy integration tests.
/// </summary>
/// <remarks>
/// Deliberately declares its own P/Invokes instead of reusing the product's
/// <c>ClipboardFormats</c>: the product caches registered ids in <c>Lazy&lt;uint&gt;</c>
/// fields, and a registration failure would then be invisible. The tests must
/// observe the real <c>RegisterClipboardFormat</c> return value.
///
/// The two flag formats are marked with <c>SetClipboardData(id, NULL)</c>,
/// which is what Windows itself does. Allocating four bytes instead would test
/// a clipboard shape that never occurs in practice.
/// </remarks>
internal static class TestClipboardWriter
{
    private const uint CFUnicodeText = 13;
    private const uint GMEM_MOVEABLE = 0x0002;

#pragma warning disable SYSLIB1054 // The task book requires DllImport in this test-only writer.
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool OpenClipboard(IntPtr hWndNewOwner);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool CloseClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool EmptyClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetClipboardData(uint uFormat, IntPtr hMem);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr GetClipboardData(uint uFormat);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint EnumClipboardFormats(uint format);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint RegisterClipboardFormat(string lpszFormat);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalAlloc(uint uFlags, UIntPtr dwBytes);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalFree(IntPtr hMem);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalLock(IntPtr hMem);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalUnlock(IntPtr hMem);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern UIntPtr GlobalSize(IntPtr hMem);
#pragma warning restore SYSLIB1054

    /// <summary>Registers a format and fails the test if Windows refuses.</summary>
    public static uint RegisterFormat(string name)
    {
        var id = RegisterClipboardFormat(name);
        Assert.NotEqual(0u, id);
        return id;
    }

    /// <summary>
    /// Replaces the clipboard with <paramref name="text"/> plus, optionally,
    /// one extra format.
    /// </summary>
    /// <param name="flagOnly">Mark the extra format with NULL data (flag convention).</param>
    public static void Write(string text, uint extraFormat = 0, byte[]? extraData = null, bool flagOnly = false)
    {
        OpenOrSkip();
        try
        {
            Assert.True(EmptyClipboard(), "EmptyClipboard failed");

            var textBytes = Encoding.Unicode.GetBytes(text + "\0");
            SetAllocated(CFUnicodeText, textBytes);

            if (extraFormat != 0)
            {
                if (flagOnly)
                {
                    // Documented convention: a NULL handle marks the format present.
                    Marshal.SetLastPInvokeError(0);
                    _ = SetClipboardData(extraFormat, IntPtr.Zero);
                    Assert.Equal(0, Marshal.GetLastPInvokeError());
                }
                else
                {
                    Assert.NotNull(extraData);
                    SetAllocated(extraFormat, extraData);
                }
            }
        }
        finally
        {
            Assert.True(CloseClipboard(), "CloseClipboard failed");
        }
    }

    /// <summary>
    /// Replaces the clipboard with <paramref name="text"/> and marks every id in
    /// <paramref name="flagFormats"/> with NULL data, in the given order.
    /// </summary>
    /// <remarks>
    /// Used to reproduce the 64-format enumeration limit: the order matters
    /// because the format that must be seen is placed last.
    /// </remarks>
    public static void WriteMany(string text, IReadOnlyList<uint> flagFormats)
    {
        OpenOrSkip();
        try
        {
            Assert.True(EmptyClipboard(), "EmptyClipboard failed");

            var textBytes = Encoding.Unicode.GetBytes(text + "\0");
            SetAllocated(CFUnicodeText, textBytes);

            foreach (var format in flagFormats)
            {
                Marshal.SetLastPInvokeError(0);
                _ = SetClipboardData(format, IntPtr.Zero);
                Assert.Equal(0, Marshal.GetLastPInvokeError());
            }
        }
        finally
        {
            Assert.True(CloseClipboard(), "CloseClipboard failed");
        }
    }

    /// <summary>Opens the clipboard, or skips the test as UNCOVERED.</summary>
    /// <remarks>
    /// The budget comes from <see cref="ClipboardTestWait"/> so this suite and
    /// the Capture suite cannot drift apart; see that type for why half a second
    /// was too short.
    /// </remarks>
    public static void OpenOrSkip()
    {
        var environmentValue = Environment.GetEnvironmentVariable(ClipboardTestWait.BudgetVariable);
        var budget = ClipboardTestWait.BudgetMilliseconds(environmentValue, WarnOnce);

        if (ClipboardTestWait.TryOpen(() => OpenClipboard(IntPtr.Zero), environmentValue, WarnOnce))
        {
            return;
        }

        Assert.Fail(
            "UNCOVERED: clipboard could not be opened within "
            + budget.ToString(System.Globalization.CultureInfo.InvariantCulture)
            + " ms (desktop locked or held by another process)");
    }

    private static Action<string> WarnOnce
    {
        get
        {
            var warned = false;
            return message =>
            {
                if (warned)
                {
                    return;
                }

                warned = true;
                Console.Error.WriteLine(message);
            };
        }
    }

    /// <summary>Reads the current CF_UNICODETEXT, or null when there is none.</summary>
    public static string? ReadTextWhileOpen()
    {
        var handle = GetClipboardData(CFUnicodeText);
        if (handle == IntPtr.Zero)
        {
            return null;
        }

        var pointer = GlobalLock(handle);
        if (pointer == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            return Marshal.PtrToStringUni(pointer);
        }
        finally
        {
            _ = GlobalUnlock(handle);
        }
    }

    /// <summary>Every format id currently on the clipboard, in enumeration order.</summary>
    public static List<uint> EnumerateIdsWhileOpen()
    {
        var ids = new List<uint>();
        var format = 0u;
        while ((format = EnumClipboardFormats(format)) != 0)
        {
            ids.Add(format);
            if (ids.Count >= 64)
            {
                break;
            }
        }

        return ids;
    }

    /// <summary>Clears the clipboard. Caller must hold it open.</summary>
    public static bool ClearWhileOpen() => EmptyClipboard();

    /// <summary>Closes the clipboard and fails the test if Windows refuses.</summary>
    public static void CloseOpen() => Assert.True(CloseClipboard(), "CloseClipboard failed");

    /// <summary>Captures enough state to put the clipboard back afterwards.</summary>
    public static ClipboardBackup Backup()
    {
        OpenOrSkip();
        try
        {
            return new ClipboardBackup(ReadTextWhileOpen(), EnumerateIdsWhileOpen());
        }
        finally
        {
            CloseOpen();
        }
    }

    /// <summary>
    /// Restores the captured text. Logs the outcome; never throws.
    /// </summary>
    /// <remarks>
    /// Only CF_UNICODETEXT is restored. When the original clipboard also held
    /// images or file lists the log says `restored-text-only` rather than
    /// claiming a full restore.
    /// </remarks>
    public static void Restore(ClipboardBackup backup, string testName)
        => Restore(backup, testName, RestoreLog.DefaultPath, backup.Text, backup.Formats);

    /// <summary>
    /// Restores the captured text and appends the outcome to
    /// <paramref name="logPath"/>; never throws.
    /// </summary>
    public static void Restore(ClipboardBackup backup, string testName, string logPath)
        => Restore(backup, testName, logPath, backup.Text, backup.Formats);

    private static void Restore(ClipboardBackup backup, string testName, string logPath, string? text, List<uint> formats)
    {
        var nonTextFormats = formats.Exists(id => id != CFUnicodeText);
        try
        {
            OpenOrSkip();
            try
            {
                if (!EmptyClipboard())
                {
                    RestoreLog.Write(logPath, testName, "restore-failed: EmptyClipboard returned FALSE");
                    return;
                }

                if (text is not null)
                {
                    var bytes = Encoding.Unicode.GetBytes(text + "\0");
                    var handle = GlobalAlloc(GMEM_MOVEABLE, (UIntPtr)(uint)bytes.Length);
                    if (handle == IntPtr.Zero)
                    {
                        RestoreLog.Write(logPath, testName, "restore-failed: GlobalAlloc returned NULL");
                        return;
                    }

                    var pointer = GlobalLock(handle);
                    if (pointer == IntPtr.Zero)
                    {
                        _ = GlobalFree(handle);
                        RestoreLog.Write(logPath, testName, "restore-failed: GlobalLock returned NULL");
                        return;
                    }

                    try
                    {
                        Marshal.Copy(bytes, 0, pointer, bytes.Length);
                    }
                    finally
                    {
                        _ = GlobalUnlock(handle);
                    }

                    if (SetClipboardData(CFUnicodeText, handle) == IntPtr.Zero)
                    {
                        _ = GlobalFree(handle);
                        RestoreLog.Write(logPath, testName, "restore-failed: SetClipboardData returned NULL");
                        return;
                    }
                }

                RestoreLog.Write(
                    logPath,
                    testName,
                    nonTextFormats ? "restored-text-only" : (text is null ? "restored-empty" : "restored-text"));
            }
            finally
            {
                _ = CloseClipboard();
            }
        }
        catch (Exception error)
        {
            RestoreLog.Write(logPath, testName, "restore-failed: " + error.GetType().Name + ": " + error.Message);
        }
    }

    /// <summary>
    /// Reads a global-memory clipboard block as bytes. Caller must hold the
    /// clipboard open. Returns null when the format is absent.
    /// </summary>
    public static byte[]? ReadFormatWhileOpen(uint format)
    {
        var handle = GetClipboardData(format);
        if (handle == IntPtr.Zero)
        {
            return null;
        }

        var size = GlobalSize(handle);
        if (size == UIntPtr.Zero)
        {
            return null;
        }

        var pointer = GlobalLock(handle);
        if (pointer == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var bytes = new byte[(int)size.ToUInt64()];
            Marshal.Copy(pointer, bytes, 0, bytes.Length);
            return bytes;
        }
        finally
        {
            _ = GlobalUnlock(handle);
        }
    }

    /// <summary>
    /// Replaces the clipboard with exactly the given blocks, in order, and no
    /// text at all. Caller keeps the clipboard open.
    /// </summary>
    /// <remarks>
    /// Used to prove which formats are produced by Windows itself rather than
    /// by the product writer: writing only <c>CF_DIB</c> and then enumerating
    /// shows whether <c>CF_BITMAP</c> is a synthesis or a real block.
    /// </remarks>
    public static void WriteRawWhileOpen(params (uint Format, byte[] Bytes)[] blocks)
    {
        Assert.True(EmptyClipboard(), "EmptyClipboard failed");

        foreach (var (format, bytes) in blocks)
        {
            SetAllocated(format, bytes);
        }
    }

    private static void SetAllocated(uint format, byte[] bytes)
    {
        var handle = GlobalAlloc(GMEM_MOVEABLE, (UIntPtr)(uint)bytes.Length);
        Assert.NotEqual(IntPtr.Zero, handle);

        var pointer = GlobalLock(handle);
        Assert.NotEqual(IntPtr.Zero, pointer);

        try
        {
            Marshal.Copy(bytes, 0, pointer, bytes.Length);
        }
        finally
        {
            _ = GlobalUnlock(handle);
        }

        var stored = SetClipboardData(format, handle);
        if (stored == IntPtr.Zero)
        {
            _ = GlobalFree(handle);
            Assert.Fail("SetClipboardData failed for format " + format.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
    }
}

/// <summary>What the clipboard looked like before a test replaced it.</summary>
internal sealed record ClipboardBackup(string? Text, List<uint> Formats);

/// <summary>Append-only restore log for the integration tests.</summary>
/// <remarks>
/// A test run must never write into <c>artifacts\audits\</c>: those trees hold
/// frozen evidence, and appending to (or truncating) another task's log is an
/// evidence-hygiene defect. The default path therefore lives in the current
/// run's scratch area, and any requested path inside an audit directory is
/// redirected there as well.
/// </remarks>
internal static class RestoreLog
{
    /// <summary>Overrides the default log path for one run.</summary>
    public const string PathVariable = "CLIPSPRITE_CLIPBOARD_RESTORE_LOG";

    /// <summary>
    /// This run's restore log. Honours <see cref="PathVariable"/>; otherwise
    /// <see cref="TestWorkspace.ResolveLog"/> (F-1, M2-4I-R2) places it under the
    /// run's scratch root. Never resolves into an <c>artifacts\audits\</c> directory.
    /// </summary>
    public static string DefaultPath
    {
        get
        {
            var overridden = Environment.GetEnvironmentVariable(PathVariable);
            var path = string.IsNullOrWhiteSpace(overridden)
                ? TestWorkspace.ResolveLog("platform", "clipboard-restore.log")
                : Path.GetFullPath(overridden);

            if (IsAuditEvidencePath(path))
            {
                throw new InvalidOperationException(
                    "restore-log-path-must-not-point-into-audit-evidence:" + path);
            }

            return path;
        }
    }

    public static void Write(string testName, string outcome) => Write(DefaultPath, testName, outcome);

    /// <summary>
    /// Returns where a write requested at <paramref name="requestedPath"/> must
    /// actually go. Requests inside <c>artifacts\audits\</c> are redirected to
    /// <see cref="DefaultPath"/> and never create a file there.
    /// </summary>
    public static string ResolveTarget(string requestedPath)
    {
        var full = Path.GetFullPath(requestedPath);
        return IsAuditEvidencePath(full) ? DefaultPath : full;
    }

    public static void Write(string logPath, string testName, string outcome)
    {
        try
        {
            var target = ResolveTarget(logPath);
            var directory = Path.GetDirectoryName(target);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var redirect = string.Equals(target, Path.GetFullPath(logPath), StringComparison.OrdinalIgnoreCase)
                ? string.Empty
                : " requested=" + Path.GetFullPath(logPath);
            var line = DateTimeOffset.Now.ToString("O", System.Globalization.CultureInfo.InvariantCulture)
                       + " " + testName + " " + outcome + redirect + "\n";
            File.AppendAllText(target, line, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }
        catch (IOException)
        {
            // The log is evidence, not a reason to fail an already-finished test.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static readonly Lazy<string> Root = new(FindRepositoryRoot);

    private static string RepositoryRoot() => Root.Value;

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "ClipSprite.sln")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        return Directory.GetCurrentDirectory();
    }

    private static bool IsAuditEvidencePath(string path)
    {
        var audits = Path.Combine(RepositoryRoot(), "artifacts", "audits")
                     .TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(path);
        return full.StartsWith(audits, StringComparison.OrdinalIgnoreCase);
    }
}
