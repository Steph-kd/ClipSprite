namespace ClipSprite.Capture;

/// <summary>The read side the capture service needs; faked in unit tests.</summary>
/// <remarks>
/// One call returns one clipboard state: text, file list and image, read while
/// a single OpenClipboard is held. There is deliberately no "read text" method:
/// a second open would see a second state.
/// </remarks>
public interface IClipboardCaptureReader
{
    /// <summary>Reads the whole clipboard payload, privacy gate first.</summary>
    Task<ClipboardPayloadReadResult> ReadPayloadWithPrivacyAsync(IntPtr ownerWindow);
}
