using ClipSprite.Core.Clipboard;

namespace ClipSprite.Platform.Windows.Clipboard;

/// <summary>
/// Everything one clipboard state holds, read in a single open (task book §5.6).
/// </summary>
/// <param name="Completed">The clipboard was opened and processed. False means it could not be opened or locked.</param>
/// <param name="Text">CF_UNICODETEXT during that open, or null when absent or refused.</param>
/// <param name="FilePaths">Paths from CF_HDROP, or null when the format was absent.</param>
/// <param name="HasFileList">CF_HDROP was on the clipboard, whether or not it yielded paths.</param>
/// <param name="HasImage">PNG, CF_DIBV5 or CF_DIB was on the clipboard, whether or not it decoded.</param>
/// <param name="ImagePng">A re-encoded PNG, or null when there was no image or it was skipped.</param>
/// <param name="ImageWidth">Decoded width; 0 when no image was decoded.</param>
/// <param name="ImageHeight">Decoded height; 0 when no image was decoded.</param>
/// <param name="Formats">Format names seen during the same open, for evidence.</param>
/// <param name="Privacy">Marker snapshot; default when the clipboard could not be opened.</param>
/// <param name="Decision">Policy outcome; <c>clipboard-unavailable</c> when not completed.</param>
/// <param name="BodyReadAttempted">True when any body format (text, HDROP, PNG, DIB) was touched.</param>
/// <param name="SkipReason">Why the image or file list was not turned into an item, or null.</param>
/// <param name="ElapsedMilliseconds">Wall time of the whole read, including back-off.</param>
/// <param name="Attempts">Open attempts made by the ladder.</param>
/// <param name="WaitedMilliseconds">Delay actually waited by the ladder.</param>
/// <param name="LastError">Win32 error from the last failure, or 0.</param>
public sealed record ClipboardPayloadSnapshot(
    bool Completed,
    string? Text,
    IReadOnlyList<string>? FilePaths,
    bool HasFileList,
    bool HasImage,
    byte[]? ImagePng,
    int ImageWidth,
    int ImageHeight,
    IReadOnlyList<string> Formats,
    ClipboardPrivacySnapshot Privacy,
    SensitivityDecision Decision,
    bool BodyReadAttempted,
    string? SkipReason,
    double ElapsedMilliseconds,
    int Attempts,
    int WaitedMilliseconds,
    int LastError);
