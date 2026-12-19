namespace ClipSprite.Core.Clipboard;

/// <summary>
/// Who owns the clipboard right now, described for the A0 owner trace.
/// </summary>
/// <param name="ProcessName">Owner's image name, or <c>unknown</c> when it cannot be read.</param>
/// <param name="WindowClass">Owner window's class name, or an empty string.</param>
/// <param name="Formats">Format names joined by <c>,</c>, or <c>unavailable</c>.</param>
/// <param name="ForegroundOwnsClipboard">True when the owner process owns the foreground window.</param>
public readonly record struct ClipboardOwnerSnapshot(
    string ProcessName,
    string WindowClass,
    string Formats,
    bool ForegroundOwnsClipboard)
{
    /// <summary>The snapshot used when the probe failed. Never claims ownership.</summary>
    public static ClipboardOwnerSnapshot Unavailable { get; } =
        new("unknown", string.Empty, "unavailable", false);
}

/// <summary>
/// Reads the owner of the clipboard for one notification. Implementations must
/// never throw: the capture path treats a throwing probe as "nothing known".
/// </summary>
public interface IClipboardOwnerProbe
{
    /// <summary>Describes the process that put the current clipboard contents there.</summary>
    ClipboardOwnerSnapshot Inspect(int ownerProcessId);
}
