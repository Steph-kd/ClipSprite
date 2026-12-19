using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using ClipSprite.Core.Clipboard;

namespace ClipSprite.Platform.Windows.Clipboard;

/// <summary>One clipboard read attempt sequence, successful or not.</summary>
public sealed record ClipboardReadResult(
    bool Success,
    string? Text,
    IReadOnlyList<string> Formats,
    double ElapsedMilliseconds,
    int Attempts,
    int WaitedMilliseconds,
    int LastError);

/// <summary>
/// One privacy-aware clipboard read: what was on the clipboard, what the
/// privacy markers said, and whether the text was touched.
/// </summary>
/// <param name="Completed">The clipboard was opened and processed. False means it could not be opened or read.</param>
/// <param name="Text">The text, or null when refused, empty, or unavailable.</param>
/// <param name="Formats">Formats seen during the same open, for evidence.</param>
/// <param name="Privacy">Marker snapshot; default when <paramref name="Completed"/> is false.</param>
/// <param name="Decision">Policy outcome; `clipboard-unavailable` when not completed.</param>
/// <param name="TextReadAttempted">True only when `GetClipboardData(CF_UNICODETEXT)` was called.</param>
/// <param name="ElapsedMilliseconds">Wall time of the whole read, including back-off.</param>
/// <param name="Attempts">Open attempts made by the ladder.</param>
/// <param name="WaitedMilliseconds">Delay actually waited by the ladder.</param>
/// <param name="LastError">Win32 error from the last failure, or 0.</param>
public sealed record ClipboardPrivacyReadResult(
    bool Completed,
    string? Text,
    IReadOnlyList<string> Formats,
    ClipboardPrivacySnapshot Privacy,
    SensitivityDecision Decision,
    bool TextReadAttempted,
    double ElapsedMilliseconds,
    int Attempts,
    int WaitedMilliseconds,
    int LastError);

/// <summary>
/// Reads CF_UNICODETEXT with the back-off ladder from
/// <see cref="ClipSprite.Core.Clipboard.ClipboardRetryPolicy"/>.
/// </summary>
/// <remarks>
/// Every OpenClipboard has a matching CloseClipboard in a finally block, whether
/// the read succeeded, found no text, was refused by the privacy policy, or
/// failed to open at all. A clipboard left open by this process would block
/// every other application on the desktop.
///
/// The privacy check runs before <c>GetClipboardData(CF_UNICODETEXT)</c> in
/// every attempt. A refusal is terminal: it is not retried, because retrying
/// would not change what the clipboard owner declared.
/// </remarks>
public sealed class ClipboardReader
{
    private const string ClipboardUnavailable = "clipboard-unavailable";

    private readonly Func<int, Task> _wait;

    public ClipboardReader(Func<int, Task>? wait = null)
    {
        _wait = wait ?? ClipboardRetryWaiter.CreateDefault();
    }

    /// <summary>
    /// Optional toggle deciding whether Windows privacy markers skip reading/storing
    /// clipboard content. Null keeps protection enabled (default).
    /// </summary>
    public Func<bool>? IsPrivacyProtectionEnabled { get; set; }

    /// <summary>
    /// M0 spike only. Product capture must call ReadTextWithPrivacyAsync.
    /// Reads the clipboard text without consulting the privacy markers.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public async Task<ClipboardReadResult> ReadTextIgnoringPrivacyAsync(IntPtr ownerWindow)
    {
        var stopwatch = Stopwatch.StartNew();
        string? text = null;
        List<string>? formats = null;
        var lastError = 0;

        var outcome = await ClipboardRetryWaiter.RunAsync(
            () => TryReadOnceIgnoringPrivacy(ownerWindow, out text, out formats, out lastError),
            _wait).ConfigureAwait(false);

        stopwatch.Stop();
        return new ClipboardReadResult(
            outcome.Success,
            text,
            formats ?? [],
            Math.Round(stopwatch.Elapsed.TotalMilliseconds, 3),
            outcome.Attempts,
            outcome.WaitedMilliseconds,
            lastError);
    }

    /// <summary>
    /// M0 spike only. Product capture must call ReadTextWithPrivacyAsync.
    /// Single attempt: open, read, enumerate, close.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public bool TryReadOnceIgnoringPrivacy(IntPtr ownerWindow, out string? text, out List<string>? formats, out int error)
    {
        text = null;
        formats = null;
        error = 0;

        if (!NativeMethods.OpenClipboard(ownerWindow))
        {
            error = Marshal.GetLastWin32Error();
            return false;
        }

        try
        {
            formats = ClipboardFormats.EnumerateNamesWhileOpen();

            var handle = NativeMethods.GetClipboardData(ClipboardFormats.CFUnicodeText);
            if (handle == IntPtr.Zero)
            {
                // Open succeeded but there is no text: a real, non-retryable
                // result (an image or a file list is on the clipboard).
                error = Marshal.GetLastWin32Error();
                return true;
            }

            var pointer = NativeMethods.GlobalLock(handle);
            if (pointer == IntPtr.Zero)
            {
                error = Marshal.GetLastWin32Error();
                return false;
            }

            try
            {
                text = Marshal.PtrToStringUni(pointer) ?? string.Empty;
            }
            finally
            {
                _ = NativeMethods.GlobalUnlock(handle);
            }

            return true;
        }
        finally
        {
            _ = NativeMethods.CloseClipboard();
        }
    }

    /// <summary>
    /// Reads the clipboard text only when the privacy markers allow it,
    /// retrying while another process holds the clipboard.
    /// </summary>
    /// <remarks>
    /// Returns the last attempt's result with the ladder's attempt count and
    /// waited time attached. The ladder is not re-run and the clipboard is not
    /// read a second time to "top up" the result.
    /// </remarks>
    public async Task<ClipboardPrivacyReadResult> ReadTextWithPrivacyAsync(IntPtr ownerWindow)
    {
        var stopwatch = Stopwatch.StartNew();
        var last = Unavailable(0, TimeSpan.Zero);

        var outcome = await ClipboardRetryWaiter.RunAsync(
            () => TryReadWithPrivacyOnce(ownerWindow, out last),
            _wait).ConfigureAwait(false);

        stopwatch.Stop();
        return last with
        {
            ElapsedMilliseconds = Math.Round(stopwatch.Elapsed.TotalMilliseconds, 3),
            Attempts = outcome.Attempts,
            WaitedMilliseconds = outcome.WaitedMilliseconds,
        };
    }

    /// <summary>
    /// Single attempt: open, enumerate, probe, decide, then (only if allowed)
    /// read the text.
    /// </summary>
    /// <remarks>
    /// Returns false only for retryable conditions: the clipboard could not be
    /// opened, or the text handle could not be locked. A privacy refusal is a
    /// completed, terminal result.
    /// </remarks>
    public bool TryReadWithPrivacyOnce(IntPtr ownerWindow, out ClipboardPrivacyReadResult attempt)
    {
        var stopwatch = Stopwatch.StartNew();

        if (!NativeMethods.OpenClipboard(ownerWindow))
        {
            attempt = Unavailable(Marshal.GetLastWin32Error(), stopwatch.Elapsed);
            return false;
        }

        try
        {
            var formatIds = ClipboardFormats.EnumerateWhileOpen();
            var formatNames = ClipboardFormats.EnumerateNamesWhileOpen();
            var privacy = ClipboardPrivacyInspector.ProbeWhileOpen(formatIds);
            var enforcePrivacy = IsPrivacyProtectionEnabled?.Invoke() ?? true;
            var decision = enforcePrivacy
                ? SensitiveClipboardPolicy.Evaluate(privacy)
                : new SensitivityDecision(true, SensitiveClipboardPolicy.ReasonAllow);

            if (!decision.Allow)
            {
                // Refusal is terminal: close and report, never read the body.
                stopwatch.Stop();
                attempt = new ClipboardPrivacyReadResult(
                    true,
                    null,
                    formatNames,
                    privacy,
                    decision,
                    false,
                    Math.Round(stopwatch.Elapsed.TotalMilliseconds, 3),
                    1,
                    0,
                    0);
                return true;
            }

            var handle = NativeMethods.GetClipboardData(ClipboardFormats.CFUnicodeText);
            if (handle == IntPtr.Zero)
            {
                // Allowed but there is no text: a real, non-retryable result.
                var error = Marshal.GetLastWin32Error();
                stopwatch.Stop();
                attempt = new ClipboardPrivacyReadResult(
                    true,
                    null,
                    formatNames,
                    privacy,
                    decision,
                    true,
                    Math.Round(stopwatch.Elapsed.TotalMilliseconds, 3),
                    1,
                    0,
                    error);
                return true;
            }

            var pointer = NativeMethods.GlobalLock(handle);
            if (pointer == IntPtr.Zero)
            {
                // Resource failure: the ladder retries, as for the old API.
                var error = Marshal.GetLastWin32Error();
                stopwatch.Stop();
                attempt = Unavailable(error, stopwatch.Elapsed) with { TextReadAttempted = true };
                return false;
            }

            string? text;
            try
            {
                text = Marshal.PtrToStringUni(pointer) ?? string.Empty;
            }
            finally
            {
                _ = NativeMethods.GlobalUnlock(handle);
            }

            stopwatch.Stop();
            attempt = new ClipboardPrivacyReadResult(
                true,
                text,
                formatNames,
                privacy,
                decision,
                true,
                Math.Round(stopwatch.Elapsed.TotalMilliseconds, 3),
                1,
                0,
                0);
            return true;
        }
        finally
        {
            _ = NativeMethods.CloseClipboard();
        }
    }

    private static ClipboardPrivacyReadResult Unavailable(int error, TimeSpan elapsed)
        => new(
            false,
            null,
            [],
            default,
            new SensitivityDecision(false, ClipboardUnavailable),
            false,
            Math.Round(elapsed.TotalMilliseconds, 3),
            1,
            0,
            error);

    /// <summary>
    /// Reads text, a file list and an image from <b>one</b> clipboard state
    /// (task book §5.6).
    /// </summary>
    public async Task<ClipboardPayloadSnapshot> ReadPayloadWithPrivacyAsync(IntPtr ownerWindow)
    {
        var stopwatch = Stopwatch.StartNew();
        var last = UnavailablePayload(0, TimeSpan.Zero);

        var outcome = await ClipboardRetryWaiter.RunAsync(
            () => TryReadPayloadWithPrivacyOnce(ownerWindow, out last),
            _wait).ConfigureAwait(false);

        stopwatch.Stop();
        return last with
        {
            ElapsedMilliseconds = Math.Round(stopwatch.Elapsed.TotalMilliseconds, 3),
            Attempts = outcome.Attempts,
            WaitedMilliseconds = outcome.WaitedMilliseconds,
        };
    }

    /// <summary>
    /// Single attempt: open once, enumerate, probe, decide, then read every body
    /// format the classification needs before closing.
    /// </summary>
    /// <remarks>
    /// Reading text and then reopening for the image would produce two different
    /// clipboard states if anything changed in between, which is exactly the
    /// kind of row that shows a preview of one thing and the blob of another.
    /// </remarks>
    public bool TryReadPayloadWithPrivacyOnce(IntPtr ownerWindow, out ClipboardPayloadSnapshot attempt)
        => TryReadPayloadWithPrivacyOnce(ownerWindow, ClipboardImageLimits.Default, out attempt);

    /// <summary>Single attempt with explicit image limits (§5.4).</summary>
    public bool TryReadPayloadWithPrivacyOnce(
        IntPtr ownerWindow,
        ClipboardImageLimits limits,
        out ClipboardPayloadSnapshot attempt)
    {
        var stopwatch = Stopwatch.StartNew();

        if (!NativeMethods.OpenClipboard(ownerWindow))
        {
            attempt = UnavailablePayload(Marshal.GetLastWin32Error(), stopwatch.Elapsed);
            return false;
        }

        try
        {
            var formatIds = ClipboardFormats.EnumerateWhileOpen();
            var formatNames = ClipboardFormats.EnumerateNamesWhileOpen();
            var privacy = ClipboardPrivacyInspector.ProbeWhileOpen(formatIds);
            var enforcePrivacy = IsPrivacyProtectionEnabled?.Invoke() ?? true;
            var decision = enforcePrivacy
                ? SensitiveClipboardPolicy.Evaluate(privacy)
                : new SensitivityDecision(true, SensitiveClipboardPolicy.ReasonAllow);

            if (!decision.Allow)
            {
                // Refusal is terminal and happens before any body format is
                // touched: not the text, not the HDROP, not the pixels.
                stopwatch.Stop();
                attempt = new ClipboardPayloadSnapshot(
                    true,
                    null,
                    null,
                    false,
                    false,
                    null,
                    0,
                    0,
                    formatNames,
                    privacy,
                    decision,
                    false,
                    null,
                    Math.Round(stopwatch.Elapsed.TotalMilliseconds, 3),
                    1,
                    0,
                    0);
                return true;
            }

            var hasFileList = formatIds.Contains(ClipboardFormats.CFHdrop);
            var hasImage = HasImageFormat(formatIds);

            var text = ReadTextWhileOpen();
            var filePaths = hasFileList ? ReadFileListWhileOpen() : null;
            var (imagePresent, image) = hasFileList
                ? (false, default(ClipboardImageResult))
                : ReadImageWhileOpen(limits);

            stopwatch.Stop();
            attempt = new ClipboardPayloadSnapshot(
                true,
                text,
                filePaths,
                hasFileList,
                hasImage && imagePresent,
                image.Ok ? image.Png : null,
                image.Width,
                image.Height,
                formatNames,
                privacy,
                decision,
                true,
                imagePresent ? image.SkipReason : (hasFileList && (filePaths is null || filePaths.Count == 0) ? "file-list-empty" : null),
                Math.Round(stopwatch.Elapsed.TotalMilliseconds, 3),
                1,
                0,
                0);
            return true;
        }
        finally
        {
            _ = NativeMethods.CloseClipboard();
        }
    }

    private static bool HasImageFormat(List<uint> formatIds)
    {
        var png = ClipboardFormats.Png;
        return (png != 0 && formatIds.Contains(png))
            || formatIds.Contains(ClipboardFormats.CFDibV5)
            || formatIds.Contains(ClipboardFormats.CFDib);
    }

    private static string? ReadTextWhileOpen()
    {
        var handle = NativeMethods.GetClipboardData(ClipboardFormats.CFUnicodeText);
        if (handle == IntPtr.Zero)
        {
            return null;
        }

        var pointer = NativeMethods.GlobalLock(handle);
        if (pointer == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            return Marshal.PtrToStringUni(pointer) ?? string.Empty;
        }
        finally
        {
            _ = NativeMethods.GlobalUnlock(handle);
        }
    }

    private static IReadOnlyList<string>? ReadFileListWhileOpen()
    {
        var handle = NativeMethods.GetClipboardData(ClipboardFormats.CFHdrop);
        if (handle == IntPtr.Zero)
        {
            return null;
        }

        return ClipboardFileListReader.Read(handle);
    }

    private static (bool Present, ClipboardImageResult Result) ReadImageWhileOpen(ClipboardImageLimits limits)
    {
        var pngId = ClipboardFormats.Png;
        if (pngId != 0 && NativeMethods.IsClipboardFormatAvailable(pngId))
        {
            var bytes = ReadHandleBytes(pngId, limits.MaxBytes, out var tooLarge);
            if (tooLarge)
            {
                return (true, new ClipboardImageResult(false, null, 0, 0, -1, "too-large"));
            }

            if (bytes is not null)
            {
                return (true, ClipboardImageCodec.FromPng(bytes, limits));
            }
        }

        foreach (var id in new[] { ClipboardFormats.CFDibV5, ClipboardFormats.CFDib })
        {
            if (!NativeMethods.IsClipboardFormatAvailable(id))
            {
                continue;
            }

            var bytes = ReadHandleBytes(id, limits.MaxBytes, out var tooLarge);
            if (tooLarge)
            {
                return (true, new ClipboardImageResult(false, null, 0, 0, -1, "too-large"));
            }

            if (bytes is not null)
            {
                return (true, ClipboardImageCodec.FromDib(bytes, limits));
            }
        }

        return (false, default);
    }

    /// <summary>
    /// Copies a clipboard handle's bytes out, refusing to copy anything past
    /// <paramref name="maxBytes"/>: the size is known from GlobalSize before the
    /// pixels are touched, so an oversized image costs nothing to reject.
    /// </summary>
    private static byte[]? ReadHandleBytes(uint format, int maxBytes, out bool tooLarge)
    {
        tooLarge = false;

        var handle = NativeMethods.GetClipboardData(format);
        if (handle == IntPtr.Zero)
        {
            return null;
        }

        var size = (long)NativeMethods.GlobalSize(handle).ToUInt64();
        if (size <= 0 || size > int.MaxValue)
        {
            return null;
        }

        if (size > maxBytes)
        {
            tooLarge = true;
            return null;
        }

        var pointer = NativeMethods.GlobalLock(handle);
        if (pointer == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var bytes = new byte[size];
            Marshal.Copy(pointer, bytes, 0, (int)size);
            return bytes;
        }
        finally
        {
            _ = NativeMethods.GlobalUnlock(handle);
        }
    }

    private static ClipboardPayloadSnapshot UnavailablePayload(int error, TimeSpan elapsed)
        => new(
            false,
            null,
            null,
            false,
            false,
            null,
            0,
            0,
            [],
            default,
            new SensitivityDecision(false, ClipboardUnavailable),
            false,
            null,
            Math.Round(elapsed.TotalMilliseconds, 3),
            1,
            0,
            error);
}
