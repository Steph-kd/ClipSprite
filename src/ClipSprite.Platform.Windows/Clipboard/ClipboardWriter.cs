using System.Runtime.InteropServices;
using ClipSprite.Core.Clipboard;

namespace ClipSprite.Platform.Windows.Clipboard;

/// <summary>Outcome of one clipboard write.</summary>
/// <param name="Success">SetClipboardData accepted the block.</param>
/// <param name="SequenceBefore">Sequence number read before opening the clipboard.</param>
/// <param name="SequenceAfter">Sequence number read after closing it.</param>
/// <param name="OwnerProcessId">Process that owns the clipboard after the write (0 = NULL owner).</param>
/// <param name="Error">Last Win32 error when the write failed.</param>
public readonly record struct ClipboardWriteResult(
    bool Success,
    uint SequenceBefore,
    uint SequenceAfter,
    uint OwnerProcessId,
    int Error)
{
    /// <summary>How far the sequence number moved (normally 1).</summary>
    public uint SequenceDelta => SequenceAfter - SequenceBefore;
}

/// <summary>
/// Writes the clipboard blocks ClipSprite publishes: text, file lists and images.
/// </summary>
/// <remarks>
/// Memory ownership is the sharp edge here:
/// <list type="bullet">
/// <item>After <c>SetClipboardData</c> returns a non-zero handle the block belongs
/// to the system; freeing it would be a double free. The catch is that the
/// memory is freed when the clipboard changes, so it must not be touched
/// afterwards either.</item>
/// <item>If <c>SetClipboardData</c> fails, the block is still ours and must be
/// freed, otherwise every failed write leaks a handle.</item>
/// </list>
/// Both paths are handled explicitly and commented at the release site.
/// </remarks>
public static class ClipboardWriter
{
    /// <summary>
    /// Writes <paramref name="text"/> as CF_UNICODETEXT.
    /// </summary>
    /// <param name="ownerWindow">
    /// Our message window (preferred: the owner becomes us, so the guard can use
    /// the owner check). <see cref="IntPtr.Zero"/> opens with a NULL owner, which
    /// is what a library using the classic clipbrd path does.
    /// </param>
    /// <summary>
    /// Writes <paramref name="text"/>, retrying with <see cref="ClipboardRetryPolicy"/>
    /// while another process holds the clipboard open.
    /// </summary>
    /// <remarks>
    /// A single <see cref="WriteText"/> call fails with ERROR_ACCESS_DENIED when
    /// anything else has the clipboard open, which on a busy desktop happens at
    /// random; the ladder turns that into a bounded wait (1,070 ms in total).
    /// The attempt count is returned so the spike can record how often the retry
    /// was actually needed.
    /// </remarks>
    public static (ClipboardWriteResult Result, int Attempts) WriteTextWithRetry(
        string text,
        IntPtr ownerWindow) =>
        WriteTextWithRetry(text, ownerWindow, static (value, handle) => WriteText(value, handle));

    /// <summary>
    /// Retry loop with an injectable write function. The seam exists so the ladder
    /// can be unit tested without touching the real clipboard.
    /// </summary>
    public static (ClipboardWriteResult Result, int Attempts) WriteTextWithRetry(
        string text,
        IntPtr ownerWindow,
        Func<string, IntPtr, ClipboardWriteResult> write)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(write);

        var result = write(text, ownerWindow);
        var attempts = 1;

        foreach (var delay in ClipboardRetryPolicy.DelaysMilliseconds)
        {
            if (result.Success)
            {
                break;
            }

            Thread.Sleep(delay);
            result = write(text, ownerWindow);
            attempts++;
        }

        return (result, attempts);
    }

    public static ClipboardWriteResult WriteText(string text, IntPtr ownerWindow)
    {
        ArgumentNullException.ThrowIfNull(text);

        var sequenceBefore = NativeMethods.GetClipboardSequenceNumber();
        if (!NativeMethods.OpenClipboard(ownerWindow))
        {
            return new ClipboardWriteResult(false, sequenceBefore, sequenceBefore, 0, Marshal.GetLastWin32Error());
        }

        var error = 0;

        try
        {
            if (!NativeMethods.EmptyClipboard())
            {
                return new ClipboardWriteResult(false, sequenceBefore, sequenceBefore, 0, Marshal.GetLastWin32Error());
            }

            var byteCount = (text.Length + 1) * sizeof(char);
            var block = NativeMethods.GlobalAlloc(NativeMethods.GMEM_MOVEABLE, (UIntPtr)(uint)byteCount);
            if (block == IntPtr.Zero)
            {
                return new ClipboardWriteResult(false, sequenceBefore, sequenceBefore, 0, Marshal.GetLastWin32Error());
            }

            var pointer = NativeMethods.GlobalLock(block);
            if (pointer == IntPtr.Zero)
            {
                _ = NativeMethods.GlobalFree(block);
                return new ClipboardWriteResult(false, sequenceBefore, sequenceBefore, 0, Marshal.GetLastWin32Error());
            }

            try
            {
                var chars = text.ToCharArray();
                Marshal.Copy(chars, 0, pointer, chars.Length);
                // UTF-16 terminator: the block was sized for length + 1 chars.
                Marshal.WriteInt16(pointer, chars.Length * sizeof(char), 0);
            }
            finally
            {
                _ = NativeMethods.GlobalUnlock(block);
            }

            if (NativeMethods.SetClipboardData(ClipboardFormats.CFUnicodeText, block) == IntPtr.Zero)
            {
                error = Marshal.GetLastWin32Error();
                // Ownership was NOT transferred: free it here or leak.
                _ = NativeMethods.GlobalFree(block);
                return new ClipboardWriteResult(false, sequenceBefore, sequenceBefore, 0, error);
            }

            // Ownership transferred to the clipboard: the system frees the block
            // when the clipboard next changes. Do NOT GlobalFree(block) here -
            // that is the double free this comment exists to prevent.
        }
        finally
        {
            _ = NativeMethods.CloseClipboard();
        }

        var sequenceAfter = NativeMethods.GetClipboardSequenceNumber();
        return new ClipboardWriteResult(true, sequenceBefore, sequenceAfter, ClipboardSequence.GetOwnerProcessId(), error);
    }

    /// <summary>
    /// Writes an image as PNG + CF_DIBV5 + CF_DIB, retrying while the clipboard
    /// is held by another process (task book §2.7).
    /// </summary>
    /// <remarks>
    /// No text format is written: a consumer that prefers CF_UNICODETEXT used to
    /// paste the "图片 659×660" summary instead of the picture (§2.7, U5).
    /// </remarks>
    public static (ClipboardWriteResult Result, int Attempts) WritePngWithRetry(
        ReadOnlySpan<byte> png,
        IntPtr ownerWindow)
    {
        var bytes = png.ToArray();
        return WriteWithRetry(static (value, handle) => WritePng(value, handle), bytes, ownerWindow);
    }

    /// <summary>Writes a file list plus its text summary, retrying while the clipboard is held.</summary>
    public static (ClipboardWriteResult Result, int Attempts) WriteFileListWithRetry(
        IReadOnlyList<string> paths,
        string summaryText,
        IntPtr ownerWindow) =>
        WriteWithRetry(
            (value, handle) => WriteFileList(value, summaryText, handle),
            paths,
            ownerWindow);

    /// <summary>
    /// Writes PNG bytes as the registered "PNG" format plus CF_DIBV5 and CF_DIB,
    /// and no text format at all (§2.7).
    /// </summary>
    public static ClipboardWriteResult WritePng(ReadOnlySpan<byte> png, IntPtr ownerWindow)
    {
        if (png.IsEmpty)
        {
            var sequence = NativeMethods.GetClipboardSequenceNumber();
            return new ClipboardWriteResult(false, sequence, sequence, 0, ErrorInvalidParameter);
        }

        var bytes = png.ToArray();
        var dib = ClipboardDibWriter.FromPng(png);
        if (dib is null)
        {
            var sequence = NativeMethods.GetClipboardSequenceNumber();
            return new ClipboardWriteResult(false, sequence, sequence, 0, ErrorInvalidParameter);
        }

        return WriteBlocks(
            ownerWindow,
            [
                (ClipboardFormats.Png, bytes),
                (ClipboardFormats.CFDibV5, dib),
                (ClipboardFormats.CFDib, dib),
            ]);
    }

    /// <summary>
    /// Writes CF_HDROP (a DROPFILES header plus a double-null-terminated UTF-16
    /// path table) and the summary as CF_UNICODETEXT.
    /// </summary>
    public static ClipboardWriteResult WriteFileList(
        IReadOnlyList<string> paths,
        string summaryText,
        IntPtr ownerWindow)
    {
        ArgumentNullException.ThrowIfNull(paths);

        var drop = BuildDropFiles(paths);
        var text = string.IsNullOrEmpty(summaryText) ? string.Join("\r\n", paths) : summaryText;
        return WriteBlocks(
            ownerWindow,
            [
                (ClipboardFormats.CFHdrop, drop),
                (ClipboardFormats.CFUnicodeText, EncodeText(text)),
            ]);
    }

    private const int ErrorInvalidParameter = 87;

    /// <summary>Shared retry ladder for the formats whose payload is not a plain string.</summary>
    private static (ClipboardWriteResult Result, int Attempts) WriteWithRetry<TPayload>(
        Func<TPayload, IntPtr, ClipboardWriteResult> write,
        TPayload payload,
        IntPtr ownerWindow)
    {
        ArgumentNullException.ThrowIfNull(write);

        var result = write(payload, ownerWindow);
        var attempts = 1;

        foreach (var delay in ClipboardRetryPolicy.DelaysMilliseconds)
        {
            if (result.Success)
            {
                break;
            }

            Thread.Sleep(delay);
            result = write(payload, ownerWindow);
            attempts++;
        }

        return (result, attempts);
    }

    /// <summary>
    /// Opens once, empties, sets each block, and closes in a finally.
    /// </summary>
    /// <remarks>
    /// EmptyClipboard runs before the first block so the formats left by the
    /// previous owner cannot survive next to ours. A failure after an earlier
    /// block was accepted leaves that block on the clipboard: the result says
    /// the write failed, and the caller's self-write guard is told so.
    /// </remarks>
    private static ClipboardWriteResult WriteBlocks(IntPtr ownerWindow, ReadOnlySpan<(uint Format, byte[] Bytes)> blocks)
    {
        var sequenceBefore = NativeMethods.GetClipboardSequenceNumber();
        if (!NativeMethods.OpenClipboard(ownerWindow))
        {
            return new ClipboardWriteResult(false, sequenceBefore, sequenceBefore, 0, Marshal.GetLastWin32Error());
        }

        var error = 0;

        try
        {
            if (!NativeMethods.EmptyClipboard())
            {
                error = Marshal.GetLastWin32Error();
                return new ClipboardWriteResult(false, sequenceBefore, sequenceBefore, 0, error);
            }

            foreach (var block in blocks)
            {
                if (!TrySetBlock(block.Format, block.Bytes, out error))
                {
                    return new ClipboardWriteResult(false, sequenceBefore, sequenceBefore, 0, error);
                }
            }
        }
        finally
        {
            _ = NativeMethods.CloseClipboard();
        }

        var sequenceAfter = NativeMethods.GetClipboardSequenceNumber();
        return new ClipboardWriteResult(true, sequenceBefore, sequenceAfter, ClipboardSequence.GetOwnerProcessId(), error);
    }

    private static bool TrySetBlock(uint format, byte[] bytes, out int error)
    {
        error = 0;
        if (bytes.Length == 0)
        {
            error = ErrorInvalidParameter;
            return false;
        }

        var block = NativeMethods.GlobalAlloc(NativeMethods.GMEM_MOVEABLE, (UIntPtr)(uint)bytes.Length);
        if (block == IntPtr.Zero)
        {
            error = Marshal.GetLastWin32Error();
            return false;
        }

        var pointer = NativeMethods.GlobalLock(block);
        if (pointer == IntPtr.Zero)
        {
            error = Marshal.GetLastWin32Error();
            _ = NativeMethods.GlobalFree(block);
            return false;
        }

        try
        {
            Marshal.Copy(bytes, 0, pointer, bytes.Length);
        }
        finally
        {
            _ = NativeMethods.GlobalUnlock(block);
        }

        if (NativeMethods.SetClipboardData(format, block) == IntPtr.Zero)
        {
            error = Marshal.GetLastWin32Error();
            // Not transferred: freeing here is required to avoid a leak.
            _ = NativeMethods.GlobalFree(block);
            return false;
        }

        return true;
    }

    private static byte[] EncodeText(string text)
    {
        var bytes = new byte[(text.Length + 1) * sizeof(char)];
        var span = bytes.AsSpan();
        for (var index = 0; index < text.Length; index++)
        {
            var value = (short)text[index];
            span[index * 2] = (byte)(value & 0xFF);
            span[(index * 2) + 1] = (byte)((value >> 8) & 0xFF);
        }

        // The last two bytes stay zero: the UTF-16 terminator.
        return bytes;
    }

    /// <summary>
    /// Builds a CF_HDROP block: a 20-byte DROPFILES header whose <c>pFiles</c>
    /// points past itself and whose <c>fWide</c> is 1, then the UTF-16 path
    /// table, each path terminated, then one extra terminator.
    /// </summary>
    private static byte[] BuildDropFiles(IReadOnlyList<string> paths)
    {
        const int HeaderSize = 20;

        var pathBytes = 0;
        foreach (var path in paths)
        {
            pathBytes += (path.Length + 1) * sizeof(char);
        }

        var buffer = new byte[HeaderSize + pathBytes + sizeof(char)];
        var header = buffer.AsSpan(0, HeaderSize);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(header[..4], HeaderSize);

        // pt (8 bytes) and fNC (4 bytes) stay zero; fWide = 1 at offset 16.
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(header.Slice(16, 4), 1);

        var offset = HeaderSize;
        foreach (var path in paths)
        {
            foreach (var character in path)
            {
                buffer[offset++] = (byte)(character & 0xFF);
                buffer[offset++] = (byte)((character >> 8) & 0xFF);
            }

            offset += sizeof(char);
        }

        return buffer;
    }
}
