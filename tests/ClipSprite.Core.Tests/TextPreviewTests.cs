using ClipSprite.Core.Clipboard;
using Xunit;

namespace ClipSprite.Core.Tests;

public class TextPreviewTests
{
    // Family emoji: man + ZWJ + woman + ZWJ + girl + ZWJ + boy = 7 scalar values
    // that must never be split by truncation. Written with escapes so the
    // source file stays readable and unambiguous.
    private const string Family = "\U0001F468\u200D\U0001F469\u200D\U0001F467\u200D\U0001F466";

    private const string Grinning = "\U0001F600";

    private const char ZeroWidthJoiner = '\u200D';

    [Fact]
    public void Null_ReturnsEmpty()
    {
        Assert.Equal(string.Empty, TextPreview.Truncate(null));
    }

    [Fact]
    public void Empty_ReturnsEmpty()
    {
        Assert.Equal(string.Empty, TextPreview.Truncate(string.Empty));
    }

    [Fact]
    public void Ascii_UnderLimit_IsUnchanged()
    {
        Assert.Equal("hello world", TextPreview.Truncate("hello world"));
    }

    [Fact]
    public void Chinese_IsCountedByScalarValue()
    {
        const string text = "一二三四五六七八九十";
        Assert.Equal("一二三四五", TextPreview.Truncate(text, 5));
    }

    [Fact]
    public void Emoji_CountsAsOneScalarValue()
    {
        // Each emoji is one scalar value but two UTF-16 chars.
        Assert.Equal(string.Concat(Grinning, Grinning), TextPreview.Truncate(string.Concat(Grinning, Grinning, Grinning), 2));
    }

    [Fact]
    public void ZwjFamily_IsKeptWhole_WhenItFits()
    {
        Assert.Equal(Family, TextPreview.Truncate(Family, 7));
    }

    [Fact]
    public void ZwjFamily_IsKeptWhole_NotSplit()
    {
        // Six ASCII scalars fit, the family's seven do not: the whole cluster is
        // dropped instead of leaving a partial ZWJ sequence behind.
        var result = TextPreview.Truncate("abcdef" + Family, 8);
        Assert.Equal("abcdef", result);
        Assert.DoesNotContain(ZeroWidthJoiner, result);
    }

    [Fact]
    public void SurrogatePair_IsNotSplit()
    {
        Assert.Equal("a", TextPreview.Truncate("a" + Grinning, 1));
        Assert.Equal("a" + Grinning, TextPreview.Truncate("a" + Grinning, 2));
    }

    [Fact]
    public void LoneSurrogate_BecomesReplacementCharacter()
    {
        var result = TextPreview.Truncate("a\uD83Db", 10);
        Assert.Equal("a�b", result);
    }

    [Fact]
    public void ExactlyFiveHundred_IsNotTruncated()
    {
        var text = new string('a', 500);
        Assert.Equal(text, TextPreview.Truncate(text));
    }

    [Fact]
    public void FourHundredNinetyNine_IsNotTruncated()
    {
        var text = new string('a', 499);
        Assert.Equal(text, TextPreview.Truncate(text));
    }

    [Fact]
    public void FiveHundredOne_IsCutToFiveHundred()
    {
        var result = TextPreview.Truncate(new string('a', 501));
        Assert.Equal(500, result.Length);
        Assert.Equal(new string('a', 500), result);
    }

    [Fact]
    public void CrLf_IsNormalizedToLf()
    {
        Assert.Equal("a\nb", TextPreview.Truncate("a\r\nb"));
    }

    [Fact]
    public void CrLf_IsOneScalarValueAfterNormalization()
    {
        Assert.Equal("a\n", TextPreview.Truncate("a\r\nb", 2));
    }

    [Fact]
    public void LoneCr_IsNormalizedToLf()
    {
        Assert.Equal("a\nb", TextPreview.Truncate("a\rb"));
    }

    [Fact]
    public void NullCharacter_BecomesSpace()
    {
        Assert.Equal("a b", TextPreview.Truncate("a\0b"));
    }

    [Fact]
    public void TabAndControlCharacters_BecomeSpace()
    {
        Assert.Equal("a b c", TextPreview.Truncate("a\tb\u0007c"));
    }

    [Fact]
    public void Truncation_AddsNoEllipsis()
    {
        var result = TextPreview.Truncate(new string('a', 600), 10);
        Assert.Equal("aaaaaaaaaa", result);
    }

    [Fact]
    public void DefaultLimit_IsFiveHundred()
    {
        Assert.Equal(500, TextPreview.DefaultMaxScalars);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void NonPositiveLimit_ReturnsEmpty(int limit)
    {
        Assert.Equal(string.Empty, TextPreview.Truncate("abc", limit));
    }
}
