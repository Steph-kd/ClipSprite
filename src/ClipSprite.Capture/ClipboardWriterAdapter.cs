using ClipSprite.Platform.Windows.Clipboard;

namespace ClipSprite.Capture;

/// <summary>Product implementation of <see cref="IClipboardCaptureWriter"/>.</summary>
public sealed class ClipboardWriterAdapter : IClipboardCaptureWriter
{
    /// <inheritdoc />
    public uint CurrentSequenceNumber => ClipboardSequence.GetSequenceNumber();

    /// <inheritdoc />
    public uint CurrentOwnerProcessId => ClipboardSequence.GetOwnerProcessId();

    /// <inheritdoc />
    public (ClipboardWriteResult Result, int Attempts) WriteTextWithRetry(string text, IntPtr ownerWindow)
        => ClipboardWriter.WriteTextWithRetry(text, ownerWindow);

    /// <inheritdoc />
    public (ClipboardWriteResult Result, int Attempts) WritePngWithRetry(
        ReadOnlySpan<byte> png,
        IntPtr ownerWindow)
        => ClipboardWriter.WritePngWithRetry(png, ownerWindow);

    /// <inheritdoc />
    public (ClipboardWriteResult Result, int Attempts) WriteFileListWithRetry(
        IReadOnlyList<string> paths,
        string summaryText,
        IntPtr ownerWindow)
        => ClipboardWriter.WriteFileListWithRetry(paths, summaryText, ownerWindow);
}
