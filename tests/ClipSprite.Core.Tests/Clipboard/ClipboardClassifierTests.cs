using ClipSprite.Core.Clipboard;
using ClipSprite.Core.History;
using Xunit;

namespace ClipSprite.Core.Tests.Clipboard;

/// <summary>
/// The classification matrix (task book §5.1): FileList beats Image beats Link
/// beats Text beats Unknown, for every combination the caller can hand in.
/// </summary>
public sealed class ClipboardClassifierTests
{
    [Theory]
    // FileList wins even when an image and a URL are also on the clipboard:
    // Explorer puts the file names on as text, so the actionable item is the list.
    [InlineData(true, true, "https://example.com", ClipItemKind.FileList)]
    [InlineData(true, true, "plain text", ClipItemKind.FileList)]
    [InlineData(true, true, null, ClipItemKind.FileList)]
    [InlineData(true, false, "https://example.com", ClipItemKind.FileList)]
    [InlineData(true, false, "plain text", ClipItemKind.FileList)]
    [InlineData(true, false, null, ClipItemKind.FileList)]
    // Image beats text: a picture copied from a browser also carries alt text.
    [InlineData(false, true, "https://example.com", ClipItemKind.Image)]
    [InlineData(false, true, "plain text", ClipItemKind.Image)]
    [InlineData(false, true, null, ClipItemKind.Image)]
    // Link only when the text is exactly one http/https URL.
    [InlineData(false, false, "https://example.com", ClipItemKind.Link)]
    [InlineData(false, false, "http://example.com/a/b", ClipItemKind.Link)]
    // Text for everything else non-blank.
    [InlineData(false, false, "example.com", ClipItemKind.Text)]
    [InlineData(false, false, "https://example.com and more", ClipItemKind.Text)]
    [InlineData(false, false, "plain text", ClipItemKind.Text)]
    // Blank text is not an item.
    [InlineData(false, false, "", ClipItemKind.Unknown)]
    [InlineData(false, false, "   ", ClipItemKind.Unknown)]
    [InlineData(false, false, null, ClipItemKind.Unknown)]
    public void PriorityMatrix(bool hasFileList, bool hasImage, string? text, ClipItemKind expected)
    {
        var kind = ClipboardClassifier.Classify(new ClipboardClassificationInput(hasFileList, hasImage, text));

        Assert.Equal(expected, kind);
    }

    [Fact]
    public void EmptySnapshotIsUnknownRatherThanAnEmptyTextItem()
    {
        Assert.Equal(ClipItemKind.Unknown, ClipboardClassifier.Classify(default));
    }

    [Fact]
    public void LinkKeepsItsOwnKindOnlyForHttpAndHttps()
    {
        Assert.Equal(
            ClipItemKind.Text,
            ClipboardClassifier.Classify(new ClipboardClassificationInput(false, false, "ftp://example.com/file")));

        Assert.Equal(
            ClipItemKind.Text,
            ClipboardClassifier.Classify(new ClipboardClassificationInput(false, false, "file:///C:/temp/a.txt")));
    }

    [Fact]
    public void FileListWithOnlyTextStillClassifiesAsFileList()
    {
        // The HDROP flag is what decides; the accompanying text is a preview hint.
        Assert.Equal(
            ClipItemKind.FileList,
            ClipboardClassifier.Classify(new ClipboardClassificationInput(true, false, "a.txt")));
    }

    [Fact]
    public void LinkKindIsAppendedAndDoesNotRenumberTheOlderKinds()
    {
        Assert.Equal(0, (int)ClipItemKind.Text);
        Assert.Equal(1, (int)ClipItemKind.Image);
        Assert.Equal(2, (int)ClipItemKind.FileList);
        Assert.Equal(3, (int)ClipItemKind.Link);
        Assert.Equal(9, (int)ClipItemKind.Unknown);
    }
}
