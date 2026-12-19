using System.IO;
using ClipSprite.App.ViewModels;
using ClipSprite.Core.Clipboard;
using ClipSprite.Core.History;
using Xunit;

namespace ClipSprite.Shell.Tests;

/// <summary>M2-4B §7: the fixed 160 px detail pane's content rules.</summary>
public sealed class HistoryDetailBuilderTests
{
    private static readonly DateTimeOffset Captured = new(2026, 11, 15, 9, 30, 0, TimeSpan.FromHours(8));

    [Fact]
    public void NoSelection_isTheEmptyPane()
    {
        var detail = HistoryDetailBuilder.Build(null, dataRoot: null);

        Assert.Equal(HistoryDetailKind.Empty, detail.Kind);
        Assert.Equal("选中一条查看完整内容", detail.Text);
        Assert.False(detail.IsTruncated);
    }

    [Fact]
    public void Text_isShownWhole_whenItFitsTheCap()
    {
        const string body = "第一行\n第二行\n第三行";

        var detail = HistoryDetailBuilder.Build(Item(ClipItemKind.Text, body), dataRoot: null);

        Assert.Equal(HistoryDetailKind.Text, detail.Kind);
        Assert.Equal(body, detail.Text);
        Assert.False(detail.IsTruncated);
    }

    [Fact]
    public void Text_isCutAtTwentyThousandCharacters_andSaysSo()
    {
        var body = new string('字', HistoryDetailBuilder.TextLimit + 137);

        var detail = HistoryDetailBuilder.Build(Item(ClipItemKind.Text, body), dataRoot: null);

        Assert.Equal(HistoryDetailBuilder.TextLimit, detail.Text.Length);
        Assert.True(detail.IsTruncated);
        Assert.Equal(new string('字', HistoryDetailBuilder.TextLimit), detail.Text);
    }

    [Fact]
    public void Link_keepsTheUrl_forTheOpenButton()
    {
        const string url = "https://example.com/a?b=1";

        var detail = HistoryDetailBuilder.Build(Item(ClipItemKind.Link, url), dataRoot: null);

        Assert.Equal(HistoryDetailKind.Link, detail.Kind);
        Assert.Equal(url, detail.Url);
        Assert.Equal(url, detail.Text);
    }

    [Fact]
    public void AMissingImageBlob_saysTheFileIsGone()
    {
        var item = new ClipItem(
            1,
            ClipItemKind.Image,
            "hash",
            "picture",
            2048,
            @"blobs\missing.png",
            Captured,
            Content: null);

        var detail = HistoryDetailBuilder.Build(item, dataRoot: "E:\\nowhere");

        Assert.Equal(HistoryDetailKind.Image, detail.Kind);
        Assert.True(detail.IsImageMissing);
        Assert.Equal("文件已丢失", detail.Text);
        Assert.Equal("文件已丢失", detail.ImageMeta);
    }

    [Fact]
    public void AnImage_readsItsDimensionsFormatAndSize()
    {
        using var scratch = new TempDirectory("history-detail-image");
        var blobs = Path.Combine(scratch.Path, "blobs");
        Directory.CreateDirectory(blobs);
        var bytes = OnePixelPng();
        File.WriteAllBytes(Path.Combine(blobs, "one.png"), bytes);

        var item = new ClipItem(
            2,
            ClipItemKind.Image,
            "hash",
            "picture",
            bytes.Length,
            @"blobs\one.png",
            Captured,
            Content: null);

        var detail = HistoryDetailBuilder.Build(item, scratch.Path);

        Assert.Equal(HistoryDetailKind.Image, detail.Kind);
        Assert.False(detail.IsImageMissing);
        Assert.Equal(Path.Combine(blobs, "one.png"), detail.ImagePath);
        Assert.Equal("1×1 · PNG · " + bytes.Length + " B", detail.ImageMeta);
    }

    [Fact]
    public void FileList_showsAtMostEightPaths_andCountsTheRest()
    {
        using var scratch = new TempDirectory("history-detail-files");
        var paths = Enumerable.Range(1, 11)
            .Select(i => Path.Combine(scratch.Path, "file-" + i + ".txt"))
            .ToArray();
        var item = Item(ClipItemKind.FileList, FileListPayload.Serialize(paths));

        var detail = HistoryDetailBuilder.Build(item, scratch.Path);

        Assert.Equal(HistoryDetailKind.Files, detail.Kind);
        Assert.NotNull(detail.Files);
        Assert.Equal(HistoryDetailBuilder.MaxFileLines, detail.Files!.Count);
        Assert.Equal(paths.Take(8).ToArray(), detail.Files.ToArray());
        Assert.Equal(3, detail.HiddenFileCount);
    }

    [Fact]
    public void FileList_exactlyAtTheLimit_hidesNoCount()
    {
        using var scratch = new TempDirectory("history-detail-files8");
        var paths = Enumerable.Range(1, 8)
            .Select(i => Path.Combine(scratch.Path, "file-" + i + ".txt"))
            .ToArray();

        var detail = HistoryDetailBuilder.Build(Item(ClipItemKind.FileList, FileListPayload.Serialize(paths)), scratch.Path);

        Assert.Equal(8, detail.Files!.Count);
        Assert.Equal(0, detail.HiddenFileCount);
    }

    [Fact]
    public void ABrokenFileList_isUnknown_notACrash()
    {
        var detail = HistoryDetailBuilder.Build(Item(ClipItemKind.FileList, "not json"), dataRoot: null);

        Assert.Equal(HistoryDetailKind.Unknown, detail.Kind);
        Assert.Equal("无法预览此类型", detail.Text);
    }

    [Fact]
    public void AnUnknownKind_isUnknown()
    {
        var detail = HistoryDetailBuilder.Build(
            new ClipItem(3, ClipItemKind.Unknown, "hash", "?", 0, null, Captured, null),
            dataRoot: null);

        Assert.Equal(HistoryDetailKind.Unknown, detail.Kind);
        Assert.Equal("无法预览此类型", detail.Text);
    }

    private static ClipItem Item(ClipItemKind kind, string content) =>
        new(0, kind, "hash", content.Length > 40 ? content[..40] : content, content.Length, null, Captured, content);

    private static byte[] OnePixelPng() => Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAFgwJ/lK3G0wAAAABJRU5ErkJggg==");
}
