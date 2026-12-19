using System.Security.Cryptography;
using System.Text;

namespace ClipSprite.Core.Clipboard;

/// <summary>What the clipboard item contains, at the granularity M1 stores.</summary>
public enum ClipboardPayloadKind
{
    Text,
    Link,
    Image,
    Files
}

/// <summary>
/// Content identity for a clipboard item: a kind prefix plus SHA-256 of the
/// canonical bytes for that kind.
/// </summary>
/// <remarks>
/// This is deliberately byte-exact. Normalizing "a\r\nb" and "a\nb" to the same
/// value would be semantic de-duplication, which belongs to the history layer,
/// not here: two byte sequences that differ are two fingerprints.
/// </remarks>
public static class ClipboardFingerprint
{
    /// <summary>Lowercase hex length of the SHA-256 part of a fingerprint.</summary>
    public const int HexLength = 64;

    public static string Compute(ClipboardPayloadKind kind, ReadOnlySpan<byte> canonicalBytes)
    {
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(canonicalBytes, hash);

        var prefix = Prefix(kind);
        var builder = new StringBuilder(prefix.Length + 1 + HexLength);
        builder.Append(prefix);
        builder.Append(':');
        foreach (var b in hash)
        {
            builder.Append(HexDigit(b >> 4));
            builder.Append(HexDigit(b & 0xF));
        }

        return builder.ToString();
    }

    /// <summary>Kind prefix as it appears in front of the hash ("text", "link", ...).</summary>
    public static string Prefix(ClipboardPayloadKind kind) => kind switch
    {
        ClipboardPayloadKind.Text => "text",
        ClipboardPayloadKind.Link => "link",
        ClipboardPayloadKind.Image => "image",
        ClipboardPayloadKind.Files => "files",
        _ => "unknown"
    };

    private static char HexDigit(int value) => (char)(value < 10 ? '0' + value : 'a' + (value - 10));
}
