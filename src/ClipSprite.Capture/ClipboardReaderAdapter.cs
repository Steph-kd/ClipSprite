using ClipSprite.Platform.Windows.Clipboard;

namespace ClipSprite.Capture;

/// <summary>Product implementation of <see cref="IClipboardCaptureReader"/>.</summary>
public sealed class ClipboardReaderAdapter : IClipboardCaptureReader
{
    private readonly ClipboardReader _reader;

    public ClipboardReaderAdapter(
        ClipboardReader? reader = null,
        Func<bool>? isPrivacyProtectionEnabled = null)
    {
        _reader = reader ?? new ClipboardReader();
        if (isPrivacyProtectionEnabled is not null)
        {
            _reader.IsPrivacyProtectionEnabled = isPrivacyProtectionEnabled;
        }
    }

    /// <inheritdoc />
    public async Task<ClipboardPayloadReadResult> ReadPayloadWithPrivacyAsync(IntPtr ownerWindow)
    {
        var snapshot = await _reader.ReadPayloadWithPrivacyAsync(ownerWindow).ConfigureAwait(false);
        return ClipboardPayloadReadResult.FromSnapshot(snapshot);
    }
}
