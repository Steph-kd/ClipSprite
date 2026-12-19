using ClipSprite.Core.Clipboard;
using Xunit;

namespace ClipSprite.Core.Tests.Clipboard;

/// <summary>
/// The URL rule (task book §5.2): a single absolute http/https URL, nothing
/// else, and a preview that drops the scheme and keeps the host.
/// </summary>
public sealed class LinkDetectorTests
{
    [Theory]
    [InlineData("https://example.com")]
    [InlineData("http://example.com")]
    [InlineData("http://example.com/path/to/page")]
    [InlineData("  https://example.com  ")]
    [InlineData("HTTPS://EXAMPLE.COM/Path")]
    [InlineData("https://example.com/a?b=1#frag")]
    [InlineData("https://例子.中国/路径")]
    [InlineData("http://localhost:8080/x")]
    [InlineData("https://example.com:8443/")]
    public void AbsoluteHttpUrlIsALink(string text)
    {
        Assert.True(LinkDetector.IsSingleAbsoluteUrl(text), text);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("example.com")]
    [InlineData("www.example.com/path")]
    [InlineData("ftp://example.com/file")]
    [InlineData("file:///C:/temp/a.txt")]
    [InlineData("mailto:someone@example.com")]
    [InlineData("https://example.com and more")]
    [InlineData("see https://example.com")]
    [InlineData("https://example.com\nhttps://example.org")]
    [InlineData("https://")]
    public void AnythingElseIsNotALink(string? text)
    {
        Assert.False(LinkDetector.IsSingleAbsoluteUrl(text), text ?? "<null>");
    }

    [Theory]
    [InlineData("https://example.com", "example.com")]
    [InlineData("https://example.com/", "example.com")]
    [InlineData("https://www.example.com", "www.example.com")]
    [InlineData("https://www.example.com/a/b", "www.example.com/a/b")]
    [InlineData("http://example.com/a?q=1#frag", "example.com/a")]
    [InlineData("  https://example.com/x  ", "example.com/x")]
    public void PreviewKeepsHostAndPathOnly(string url, string expected)
    {
        Assert.Equal(expected, LinkDetector.FormatPreview(url));
    }

    [Fact]
    public void PreviewOfBlankTextIsEmpty()
    {
        Assert.Equal(string.Empty, LinkDetector.FormatPreview(null!));
        Assert.Equal(string.Empty, LinkDetector.FormatPreview("  "));
    }

    [Fact]
    public void LongPreviewIsCutToTheScalarLimitWithOneEllipsis()
    {
        var url = "https://example.com/" + new string('a', 200);

        var preview = LinkDetector.FormatPreview(url);

        Assert.Equal(LinkDetector.MaxPreviewScalars, LinkDetector.ScalarCount(preview));
        Assert.EndsWith(LinkDetector.Ellipsis, preview, StringComparison.Ordinal);
        Assert.Equal(1, preview.Split(LinkDetector.Ellipsis).Length - 1);
    }

    [Fact]
    public void PreviewNeverCutsThroughASurrogatePair()
    {
        var url = "https://example.com/" + string.Concat(Enumerable.Repeat("😄", 200));

        var preview = LinkDetector.FormatPreview(url);

        Assert.DoesNotContain('\uFFFD', preview);
        Assert.True(LinkDetector.ScalarCount(preview) <= LinkDetector.MaxPreviewScalars);
    }

    [Fact]
    public void AWwwHostKeepsItsPrefixBecauseItIsADifferentSite()
    {
        Assert.Equal("www.example.com", LinkDetector.FormatPreview("https://www.example.com"));
        Assert.Equal("example.com", LinkDetector.FormatPreview("https://example.com"));
    }
}
