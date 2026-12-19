using System.Text;
using ClipSprite.Core.Clipboard;
using Xunit;

namespace ClipSprite.Core.Tests;

public class ClipboardFingerprintTests
{
    [Fact]
    public void SameKind_SameBytes_IsStable()
    {
        var a = ClipboardFingerprint.Compute(ClipboardPayloadKind.Text, "hello"u8);
        var b = ClipboardFingerprint.Compute(ClipboardPayloadKind.Text, Encoding.UTF8.GetBytes("hello"));
        Assert.Equal(a, b);
    }

    [Fact]
    public void SameKind_DifferentBytes_Differs()
    {
        var a = ClipboardFingerprint.Compute(ClipboardPayloadKind.Text, "hello"u8);
        var b = ClipboardFingerprint.Compute(ClipboardPayloadKind.Text, "hellp"u8);
        Assert.NotEqual(a, b);
    }

    [Fact]
    public void DifferentKind_SameBytes_Differs()
    {
        var text = ClipboardFingerprint.Compute(ClipboardPayloadKind.Text, "hello"u8);
        var link = ClipboardFingerprint.Compute(ClipboardPayloadKind.Link, "hello"u8);
        Assert.NotEqual(text, link);
        Assert.Equal("text:" + text["text:".Length..], text);
        Assert.StartsWith("link:", link);
        Assert.Equal(text["text:".Length..], link["link:".Length..]);
    }

    [Theory]
    [InlineData(ClipboardPayloadKind.Text, "text")]
    [InlineData(ClipboardPayloadKind.Link, "link")]
    [InlineData(ClipboardPayloadKind.Image, "image")]
    [InlineData(ClipboardPayloadKind.Files, "files")]
    public void Fingerprint_StartsWithKindPrefix(ClipboardPayloadKind kind, string prefix)
    {
        var value = ClipboardFingerprint.Compute(kind, ReadOnlySpan<byte>.Empty);
        Assert.StartsWith(prefix + ":", value);
        Assert.Equal(prefix.Length + 1 + ClipboardFingerprint.HexLength, value.Length);
    }

    [Fact]
    public void HexPart_IsLowercaseAndSixtyFourCharacters()
    {
        var value = ClipboardFingerprint.Compute(ClipboardPayloadKind.Image, new byte[] { 1, 2, 3, 4 });
        var hex = value["image:".Length..];
        Assert.Equal(64, hex.Length);
        Assert.All(hex, static c => Assert.True(char.IsAsciiDigit(c) || (c >= 'a' && c <= 'f'), $"unexpected hex character '{c}'"));
    }

    [Fact]
    public void KnownVector_Hello_MatchesSha256()
    {
        // SHA-256("hello"), independent of the implementation under test.
        var value = ClipboardFingerprint.Compute(ClipboardPayloadKind.Text, "hello"u8);
        Assert.Equal("text:2cf24dba5fb0a30e26e83b2ac5b9e29e1b161e5c1fa7425e73043362938b9824", value);
    }

    [Fact]
    public void EmptyBytes_IsHashed_NotEmptyString()
    {
        var value = ClipboardFingerprint.Compute(ClipboardPayloadKind.Files, ReadOnlySpan<byte>.Empty);
        Assert.Equal("files:e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855", value);
    }

    [Fact]
    public void LineEndingDifference_ChangesFingerprint()
    {
        // No semantic de-duplication here: CRLF and LF are different bytes.
        var lf = ClipboardFingerprint.Compute(ClipboardPayloadKind.Text, "a\nb"u8);
        var crlf = ClipboardFingerprint.Compute(ClipboardPayloadKind.Text, "a\r\nb"u8);
        Assert.NotEqual(lf, crlf);
    }
}
