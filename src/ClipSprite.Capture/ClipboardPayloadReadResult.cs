using ClipSprite.Core.Clipboard;
using ClipSprite.Core.History;
using ClipSprite.Platform.Windows.Clipboard;

namespace ClipSprite.Capture;

/// <summary>
/// One clipboard read, classified and formatted for storage (task book §5.6).
/// </summary>
/// <param name="Completed">The clipboard was opened and processed.</param>
/// <param name="Kind">What the snapshot is, from the §5.1 priority ladder.</param>
/// <param name="Text">The text on the clipboard, or null.</param>
/// <param name="Content">What is stored in <c>items.content</c>: the text, or the file-list JSON.</param>
/// <param name="Preview">What the row shows (§5.8).</param>
/// <param name="ImagePng">The re-encoded PNG, or null.</param>
/// <param name="ImageWidth">Decoded width; 0 when there is no image.</param>
/// <param name="ImageHeight">Decoded height; 0 when there is no image.</param>
/// <param name="FilePaths">Paths from CF_HDROP, or null.</param>
/// <param name="Privacy">Marker snapshot from the same open.</param>
/// <param name="Decision">Policy outcome; the body is untouched when it refuses.</param>
/// <param name="BodyReadAttempted">True when any body format was touched.</param>
/// <param name="SkipReason">Why the payload is incomplete (image too large, empty file list), or null.</param>
/// <param name="ElapsedMilliseconds">Wall time of the read, including back-off.</param>
/// <param name="Attempts">Open attempts made by the ladder.</param>
/// <param name="WaitedMilliseconds">Delay actually waited by the ladder.</param>
/// <param name="LastError">Win32 error from the last failure, or 0.</param>
public sealed record ClipboardPayloadReadResult(
    bool Completed,
    ClipItemKind Kind,
    string? Text,
    string? Content,
    string? Preview,
    byte[]? ImagePng,
    int ImageWidth,
    int ImageHeight,
    IReadOnlyList<string>? FilePaths,
    ClipboardPrivacySnapshot Privacy,
    SensitivityDecision Decision,
    bool BodyReadAttempted,
    string? SkipReason,
    double ElapsedMilliseconds,
    int Attempts,
    int WaitedMilliseconds,
    int LastError)
{
    /// <summary>Preview used when an image could not be decoded.</summary>
    public const string ImageFallbackPreview = "图片";

    /// <summary>
    /// Applies the classification and preview rules to a raw platform snapshot.
    /// </summary>
    /// <remarks>
    /// Everything here is derived from one open, so the kind, the preview and
    /// the bytes can never describe two different clipboard states.
    /// </remarks>
    public static ClipboardPayloadReadResult FromSnapshot(ClipboardPayloadSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        if (!snapshot.Completed)
        {
            return new ClipboardPayloadReadResult(
                false,
                ClipItemKind.Unknown,
                null,
                null,
                null,
                null,
                0,
                0,
                null,
                snapshot.Privacy,
                snapshot.Decision,
                snapshot.BodyReadAttempted,
                snapshot.SkipReason,
                snapshot.ElapsedMilliseconds,
                snapshot.Attempts,
                snapshot.WaitedMilliseconds,
                snapshot.LastError);
        }

        if (!snapshot.Decision.Allow)
        {
            // The body was never touched; nothing may be derived from it.
            return new ClipboardPayloadReadResult(
                true,
                ClipItemKind.Unknown,
                null,
                null,
                null,
                null,
                0,
                0,
                null,
                snapshot.Privacy,
                snapshot.Decision,
                snapshot.BodyReadAttempted,
                snapshot.SkipReason,
                snapshot.ElapsedMilliseconds,
                snapshot.Attempts,
                snapshot.WaitedMilliseconds,
                snapshot.LastError);
        }

        var kind = ClipboardClassifier.Classify(
            new ClipboardClassificationInput(snapshot.HasFileList, snapshot.HasImage, snapshot.Text));

        var (content, preview) = kind switch
        {
            ClipItemKind.Text => (snapshot.Text, TextPreview.Truncate(snapshot.Text)),
            ClipItemKind.Link => (snapshot.Text, LinkDetector.FormatPreview(snapshot.Text!)),
            ClipItemKind.FileList => (
                FileListPayload.Serialize(snapshot.FilePaths ?? []),
                FileListPayload.BuildPreview(snapshot.FilePaths ?? [])),
            ClipItemKind.Image => (
                null,
                snapshot.ImagePng is null
                    ? ImageFallbackPreview
                    : "PNG · " + snapshot.ImageWidth.ToString(System.Globalization.CultureInfo.InvariantCulture)
                      + "×" + snapshot.ImageHeight.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            _ => (null, null),
        };

        return new ClipboardPayloadReadResult(
            true,
            kind,
            snapshot.Text,
            content,
            preview,
            snapshot.ImagePng,
            snapshot.ImageWidth,
            snapshot.ImageHeight,
            snapshot.FilePaths,
            snapshot.Privacy,
            snapshot.Decision,
            snapshot.BodyReadAttempted,
            snapshot.SkipReason,
            snapshot.ElapsedMilliseconds,
            snapshot.Attempts,
            snapshot.WaitedMilliseconds,
            snapshot.LastError);
    }
}
