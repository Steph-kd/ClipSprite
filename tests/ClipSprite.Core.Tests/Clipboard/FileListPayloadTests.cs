using System.IO;
using System.Text.Json;
using ClipSprite.Core.Clipboard;
using Xunit;

namespace ClipSprite.Core.Tests.Clipboard;

/// <summary>
/// The stored file-list payload (task book §5.3): a bounded JSON array of
/// paths, a preview that names at most two of them, and no exceptions on junk.
/// </summary>
public sealed class FileListPayloadTests
{
    [Fact]
    public void MoreThanTwoHundredPathsAreCutInCopyOrder()
    {
        var paths = Enumerable.Range(0, 250).Select(index => $@"C:\tmp\file-{index}.txt").ToList();

        var payload = FileListPayload.Serialize(paths);
        var parsed = FileListPayload.TryParse(payload);

        Assert.Equal(FileListPayload.MaxEntries, parsed.Count);
        Assert.Equal(paths[0], parsed[0]);
        Assert.Equal(paths[FileListPayload.MaxEntries - 1], parsed[^1]);
        Assert.DoesNotContain(paths[^1], payload, StringComparison.Ordinal);
    }

    [Fact]
    public void ExactlyTwoHundredPathsAreKeptWhole()
    {
        var paths = Enumerable.Range(0, FileListPayload.MaxEntries).Select(index => $@"C:\f\{index}").ToList();

        Assert.Equal(FileListPayload.MaxEntries, FileListPayload.TryParse(FileListPayload.Serialize(paths)).Count);
    }

    [Fact]
    public void EmptyInputSerializesToAnEmptyArray()
    {
        Assert.Equal("[]", FileListPayload.Serialize([]));
        Assert.Empty(FileListPayload.TryParse("[]"));
    }

    [Fact]
    public void NonAsciiPathsAreNotEscaped()
    {
        var payload = FileListPayload.Serialize([@"C:\用户\文档\报告 2026.docx"]);

        Assert.Contains("报告", payload, StringComparison.Ordinal);
        Assert.DoesNotContain(@"\u", payload, StringComparison.Ordinal);
        Assert.Equal([@"C:\用户\文档\报告 2026.docx"], FileListPayload.TryParse(payload));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("{")]
    [InlineData("not json at all")]
    [InlineData("{\"a\":1}")]
    [InlineData("42")]
    public void InvalidPayloadYieldsAnEmptyListWithoutThrowing(string? payload)
    {
        Assert.Empty(FileListPayload.TryParse(payload));
    }

    [Fact]
    public void NonStringEntriesAreSkipped()
    {
        Assert.Equal(["a.txt"], FileListPayload.TryParse("[\"a.txt\", 3, null, {\"x\":1}]"));
    }

    [Fact]
    public void AParsedPayloadSurvivesAJsonRoundTrip()
    {
        var paths = new[] { @"C:\a\b.txt", @"C:\目录\c.png" };
        var payload = FileListPayload.Serialize(paths);

        using var document = JsonDocument.Parse(payload);
        Assert.Equal(JsonValueKind.Array, document.RootElement.ValueKind);
        Assert.Equal(paths, FileListPayload.TryParse(payload));
    }

    [Fact]
    public void PreviewNamesOneFile()
    {
        Assert.Equal("1 个文件 · a.txt", FileListPayload.BuildPreview([@"C:\tmp\a.txt"]));
    }

    [Fact]
    public void PreviewNamesTwoFilesSeparatedByAComma()
    {
        Assert.Equal(
            "2 个文件 · a.txt,b.png",
            FileListPayload.BuildPreview([@"C:\tmp\a.txt", @"D:\pics\b.png"]));
    }

    [Fact]
    public void PreviewSaysDengPastTheSecondName()
    {
        var preview = FileListPayload.BuildPreview([@"C:\tmp\a.txt", @"C:\tmp\b.txt", @"C:\tmp\c.txt"]);

        Assert.Equal("3 个文件 · a.txt,b.txt 等", preview);
    }

    [Fact]
    public void ADirectoryWithATrailingSeparatorStillShowsItsLastSegment()
    {
        Assert.Equal("1 个文件 · folder", FileListPayload.BuildPreview([@"C:\tmp\folder\"]));
    }

    [Fact]
    public void PreviewOfAnEmptyListIsEmpty()
    {
        Assert.Equal(string.Empty, FileListPayload.BuildPreview([]));
    }

    [Fact]
    public void LongPreviewIsCutWithOneEllipsis()
    {
        var longName = new string('文', 200);
        var preview = FileListPayload.BuildPreview([$@"C:\tmp\{longName}.txt"]);

        Assert.True(LinkDetector.ScalarCount(preview) <= FileListPayload.MaxPreviewScalars);
        Assert.EndsWith(FileListPayload.Ellipsis, preview, StringComparison.Ordinal);
        Assert.Equal(1, preview.Split(FileListPayload.Ellipsis).Length - 1);
    }

    [Fact]
    public void ExistingOnlyKeepsFilesAndDirectoriesAndDropsTheRest()
    {
        var root = Path.Combine(Path.GetTempPath(), "clipsprites-filelist-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var file = Path.Combine(root, "a.txt");
        File.WriteAllText(file, "x");
        var folder = Path.Combine(root, "folder");
        Directory.CreateDirectory(folder);
        var gone = Path.Combine(root, "missing.txt");

        try
        {
            var existing = FileListPayload.ExistingOnly([file, folder, gone]);

            Assert.Equal([file, folder], existing);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void ExistingOnlyToleratesBlankAndNullEntries()
    {
        var root = Path.Combine(Path.GetTempPath(), "clipsprites-filelist-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var file = Path.Combine(root, "a.txt");
        File.WriteAllText(file, "x");

        try
        {
            Assert.Equal([file], FileListPayload.ExistingOnly([null!, "  ", file]));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void ExistingOnlyOfAnEmptyListIsEmpty()
    {
        Assert.Empty(FileListPayload.ExistingOnly([]));
    }
}
