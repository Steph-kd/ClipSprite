using ClipSprite.Platform.Windows.Clipboard;

namespace ClipSprite.Capture;

/// <summary>The write side the capture service needs; faked in unit tests.</summary>
public interface IClipboardCaptureWriter
{
    /// <summary>Clipboard sequence number right now.</summary>
    uint CurrentSequenceNumber { get; }

    /// <summary>Process that owns the clipboard, or 0 for a NULL owner.</summary>
    uint CurrentOwnerProcessId { get; }

    /// <summary>Writes text with the platform retry ladder.</summary>
    (ClipboardWriteResult Result, int Attempts) WriteTextWithRetry(string text, IntPtr ownerWindow);

    /// <summary>Writes a PNG as image-only formats with the platform retry ladder.</summary>
    (ClipboardWriteResult Result, int Attempts) WritePngWithRetry(
        ReadOnlySpan<byte> png,
        IntPtr ownerWindow);

    /// <summary>Writes a CF_HDROP file list plus a text summary with the platform retry ladder.</summary>
    (ClipboardWriteResult Result, int Attempts) WriteFileListWithRetry(
        IReadOnlyList<string> paths,
        string summaryText,
        IntPtr ownerWindow);
}
