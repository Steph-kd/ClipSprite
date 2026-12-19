using System.IO;
using System.Text;
using ClipSprite.Core.Clipboard;
using ClipSprite.Core.History;
using ClipSprite.Platform.Windows.Clipboard;
using ClipSprite.Storage;
using Xunit;

namespace ClipSprite.Capture.Tests;

/// <summary>
/// §5.6/§5.9/§5.10: one notification produces one row, whatever the kind, and
/// the blob, the row and the quota always agree.
/// </summary>
public sealed class MultimediaCaptureTests
{
    /// <summary>A real 1×1 PNG, so the thumbnail path exercises Skia decode.</summary>
    private const string OnePixelPng =
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==";

    [Fact]
    public async Task ImageCopy_StoresPngAndARelativeBlobPath()
    {
        using var harness = new CaptureHarness();
        var png = Convert.FromBase64String(OnePixelPng);
        harness.Reader.Fallback = Reads.AllowImage(png, 1, 1);

        harness.Service.OnClipboardUpdate();
        await harness.Service.WaitForIdleAsync(TimeSpan.FromSeconds(5));

        var captured = harness.SingleEvent();
        Assert.Equal(CaptureDisposition.Captured, captured.Disposition);

        var item = harness.Store.GetRecent(1).Single();
        Assert.Equal(ClipItemKind.Image, item.Kind);
        Assert.Equal(png.Length, item.ByteSize);
        Assert.Equal("blobs", item.BlobPath!.Split('\\')[0]);
        Assert.DoesNotContain(":", item.BlobPath, StringComparison.Ordinal);
        Assert.Equal(png, File.ReadAllBytes(Path.Combine(harness.Directory, item.BlobPath)));
    }

    [Fact]
    public async Task ImageCopy_WritesAThumbnailNextToIt()
    {
        using var harness = new CaptureHarness();
        harness.Reader.Fallback = Reads.AllowImage(Convert.FromBase64String(OnePixelPng), 1, 1);

        harness.Service.OnClipboardUpdate();
        await harness.Service.WaitForIdleAsync(TimeSpan.FromSeconds(5));

        var item = harness.Store.GetRecent(1).Single();
        var hash = Path.GetFileNameWithoutExtension(item.BlobPath);
        var thumb = Path.Combine(harness.Directory, "blobs", "thumbs", hash + ".png");

        Assert.True(File.Exists(thumb));
    }

    [Fact]
    public async Task ImageCopy_PreviewCarriesThePixelSize()
    {
        using var harness = new CaptureHarness();
        harness.Reader.Fallback = Reads.AllowImage(width: 800, height: 600);

        harness.Service.OnClipboardUpdate();
        await harness.Service.WaitForIdleAsync(TimeSpan.FromSeconds(5));

        Assert.Equal("PNG · 800×600", harness.Store.GetRecent(1).Single().Preview);
    }

    [Fact]
    public async Task UndecodableImage_IsSkippedRatherThanStoredWithoutBytes()
    {
        using var harness = new CaptureHarness();
        harness.Reader.Fallback = Reads.AllowImage(png: null, width: 0, height: 0) with
        {
            Kind = ClipItemKind.Image,
            Preview = ClipboardPayloadReadResult.ImageFallbackPreview,
            ImagePng = null,
            SkipReason = "decode-failed",
        };

        harness.Service.OnClipboardUpdate();
        await harness.Service.WaitForIdleAsync(TimeSpan.FromSeconds(5));

        var captured = harness.SingleEvent();
        Assert.Equal(CaptureDisposition.SkippedNoContent, captured.Disposition);
        Assert.Equal("image:decode-failed", captured.Reason);
        Assert.Equal(0, harness.Store.GetDiagnostics().ItemCount);
    }

    [Fact]
    public async Task FileListCopy_StoresJsonContentAndCountedPreview()
    {
        using var harness = new CaptureHarness();
        harness.Reader.Fallback = Reads.AllowFiles(@"C:\one\报表.xlsx", @"C:\two\b.png", @"C:\three\c.txt");

        harness.Service.OnClipboardUpdate();
        await harness.Service.WaitForIdleAsync(TimeSpan.FromSeconds(5));

        var item = harness.Store.GetRecent(1).Single();
        Assert.Equal(ClipItemKind.FileList, item.Kind);
        Assert.Null(item.BlobPath);

        var parsed = FileListPayload.TryParse(item.Content);
        Assert.Equal(3, parsed.Count);
        Assert.StartsWith("3 个文件 · ", item.Preview, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LinkCopy_IsStoredAsALink()
    {
        using var harness = new CaptureHarness();
        harness.Reader.Fallback = Reads.Allow("https://example.com/docs/page?x=1");

        harness.Service.OnClipboardUpdate();
        await harness.Service.WaitForIdleAsync(TimeSpan.FromSeconds(5));

        var item = harness.Store.GetRecent(1).Single();
        Assert.Equal(ClipItemKind.Link, item.Kind);
        Assert.Equal("example.com/docs/page", item.Preview);
    }

    [Fact]
    public async Task OversizedItem_IsSkippedTooLargeAndLeavesNoRow()
    {
        using var harness = new CaptureHarness(new CaptureOptions(
            TimeSpan.Zero,
            RetentionCount: 10,
            DiskQuotaBytes: 1_073_741_824,
            MaxItemBytes: 16));
        harness.Reader.Fallback = Reads.Allow(new string('x', 64));

        harness.Service.OnClipboardUpdate();
        await harness.Service.WaitForIdleAsync(TimeSpan.FromSeconds(5));

        var captured = harness.SingleEvent();
        Assert.Equal(CaptureDisposition.SkippedTooLarge, captured.Disposition);
        Assert.False(captured.FeedbackEligible);
        Assert.Equal(0, harness.Store.GetDiagnostics().ItemCount);
    }

    [Fact]
    public async Task RetentionIsAppliedAfterEveryCapture()
    {
        using var harness = new CaptureHarness(new CaptureOptions(TimeSpan.Zero, RetentionCount: 2));

        for (var index = 0; index < 4; index++)
        {
            harness.Reader.Fallback = Reads.Allow("retained-" + index);
            harness.Service.OnClipboardUpdate();
            await harness.Service.WaitForIdleAsync(TimeSpan.FromSeconds(5));
        }

        Assert.Equal(2, harness.Store.GetRecent(10).Count);
    }

    [Fact]
    public async Task RetentionAlsoRemovesTheBlobOfTheTrimmedImage()
    {
        using var harness = new CaptureHarness(new CaptureOptions(TimeSpan.Zero, RetentionCount: 1));
        var png = Convert.FromBase64String(OnePixelPng);

        harness.Reader.Fallback = Reads.AllowImage(png, 1, 1);
        harness.Service.OnClipboardUpdate();
        await harness.Service.WaitForIdleAsync(TimeSpan.FromSeconds(5));
        Assert.NotEmpty(Directory.GetFiles(Path.Combine(harness.Directory, "blobs"), "*.png", SearchOption.AllDirectories));

        harness.Reader.Fallback = Reads.Allow("a later text wins on age");
        harness.Service.OnClipboardUpdate();
        await harness.Service.WaitForIdleAsync(TimeSpan.FromSeconds(5));

        Assert.Single(harness.Store.GetRecent(10));
        Assert.Empty(Directory.GetFiles(Path.Combine(harness.Directory, "blobs"), "*.png", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task QuotaIsEnforcedAfterEveryCapture()
    {
        using var harness = new CaptureHarness(new CaptureOptions(
            TimeSpan.Zero,
            RetentionCount: 10,
            DiskQuotaBytes: 200,
            MaxItemBytes: 1024));

        harness.Reader.Fallback = Reads.Allow(new string('a', 100));
        harness.Service.OnClipboardUpdate();
        await harness.Service.WaitForIdleAsync(TimeSpan.FromSeconds(5));

        harness.Reader.Fallback = Reads.Allow(new string('b', 100));
        harness.Service.OnClipboardUpdate();
        await harness.Service.WaitForIdleAsync(TimeSpan.FromSeconds(5));

        harness.Reader.Fallback = Reads.Allow(new string('c', 100));
        harness.Service.OnClipboardUpdate();
        await harness.Service.WaitForIdleAsync(TimeSpan.FromSeconds(5));

        Assert.True(harness.Store.GetTotalByteSize() <= 200);
        var contents = harness.Store.GetRecent(10).Select(item => item.Content).ToArray();
        Assert.Contains(new string('c', 100), contents);
        Assert.DoesNotContain(new string('a', 100), contents);
    }

    [Fact]
    public async Task QuotaNeverDeletesTheRowJustCaptured()
    {
        using var harness = new CaptureHarness(new CaptureOptions(
            TimeSpan.Zero,
            RetentionCount: 10,
            DiskQuotaBytes: 10,
            MaxItemBytes: 1024));
        harness.Reader.Fallback = Reads.Allow(new string('z', 120));

        harness.Service.OnClipboardUpdate();
        await harness.Service.WaitForIdleAsync(TimeSpan.FromSeconds(5));

        Assert.Single(harness.Store.GetRecent(10));
        Assert.Equal(HistoryStore.QuotaOverflowSingleItem, harness.Store.LastQuotaReason);
        Assert.Equal(CaptureDisposition.Captured, harness.SingleEvent().Disposition);
    }

    [Fact]
    public async Task BlobWriteFailure_LeavesNoHalfRow()
    {
        using var harness = new CaptureHarness();
        // A file where the blob directory should be makes every write throw.
        var blocker = Path.Combine(harness.Directory, "blobs");
        if (!Directory.Exists(blocker))
        {
            File.WriteAllText(blocker, "not a directory");
        }

        harness.Reader.Fallback = Reads.AllowImage(Convert.FromBase64String(OnePixelPng), 1, 1);
        harness.Service.OnClipboardUpdate();
        await harness.Service.WaitForIdleAsync(TimeSpan.FromSeconds(5));

        var captured = harness.SingleEvent();
        Assert.Equal(CaptureDisposition.FailedStore, captured.Disposition);
        Assert.Equal(0, harness.Store.GetDiagnostics().ItemCount);
    }

    [Fact]
    public async Task CopyImageAsync_WritesPngAndArmsTheGuard()
    {
        using var harness = new CaptureHarness();
        var png = Convert.FromBase64String(OnePixelPng);

        var (result, attempts) = await harness.Service.CopyItemAsync(
            ClipItemKind.Image, null, png, null);

        Assert.True(result.Success);
        Assert.Equal(1, attempts);
        Assert.Equal(1, harness.Writer.Writes);
        Assert.Equal(png, harness.Writer.LastPng);
        // §2.7: an image write carries no text block at all, so a consumer that
        // prefers text cannot paste a summary instead of the picture.
        Assert.Null(harness.Writer.LastText);

        harness.Writer.OwnerProcessId = (uint)Environment.ProcessId;
        harness.Service.OnClipboardUpdate();
        await harness.Service.WaitForIdleAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(CaptureDisposition.SkippedSelfWrite, harness.SingleEvent().Disposition);
        Assert.Equal(0, harness.Store.GetDiagnostics().ItemCount);
    }

    [Fact]
    public async Task CopyFileListAsync_WritesPathsAndArmsTheGuard()
    {
        using var harness = new CaptureHarness();
        string[] paths = [@"C:\a\one.txt", @"C:\a\two.txt"];

        var (result, _) = await harness.Service.CopyItemAsync(
            ClipItemKind.FileList, null, null, paths);

        Assert.True(result.Success);
        Assert.Equal(1, harness.Writer.Writes);
        Assert.Equal(paths, harness.Writer.LastPaths);

        harness.Writer.OwnerProcessId = (uint)Environment.ProcessId;
        harness.Service.OnClipboardUpdate();
        await harness.Service.WaitForIdleAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(CaptureDisposition.SkippedSelfWrite, harness.SingleEvent().Disposition);
        Assert.Equal(0, harness.Store.GetDiagnostics().ItemCount);
    }

    [Fact]
    public async Task CopyImageTwice_DoesNotCreateHistoryRows()
    {
        using var harness = new CaptureHarness();
        var png = Convert.FromBase64String(OnePixelPng);

        await harness.Service.CopyItemAsync(ClipItemKind.Image, null, png, null);
        harness.Writer.OwnerProcessId = (uint)Environment.ProcessId;
        harness.Service.OnClipboardUpdate();
        await harness.Service.WaitForIdleAsync(TimeSpan.FromSeconds(5));

        await harness.Service.CopyItemAsync(ClipItemKind.Image, null, png, null);
        harness.Service.OnClipboardUpdate();
        await harness.Service.WaitForIdleAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(0, harness.Store.GetDiagnostics().ItemCount);
    }

    [Fact]
    public async Task CopyFailure_DisarmsTheGuard()
    {
        using var harness = new CaptureHarness();
        harness.Writer.Results.Enqueue(new ClipboardWriteResult(false, 1, 1, 0, 5));

        var (result, _) = await harness.Service.CopyItemAsync(
            ClipItemKind.Image, null, Convert.FromBase64String(OnePixelPng), null);

        Assert.False(result.Success);

        harness.Writer.OwnerProcessId = (uint)Environment.ProcessId;
        harness.Reader.Fallback = Reads.Allow("real copy after a failed one");
        harness.Service.OnClipboardUpdate();
        await harness.Service.WaitForIdleAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(CaptureDisposition.Captured, harness.SingleEvent().Disposition);
        Assert.Single(harness.Store.GetRecent(10));
    }

    [Fact]
    public async Task TextCopyStillWorksThroughCopyItemAsync()
    {
        using var harness = new CaptureHarness();

        var (result, _) = await harness.Service.CopyItemAsync(
            ClipItemKind.Text, "plain body", null, null);

        Assert.True(result.Success);
        Assert.Equal("plain body", harness.Writer.LastText);
        Assert.Null(harness.Writer.LastPng);
        Assert.Null(harness.Writer.LastPaths);
    }

    [Fact]
    public async Task EmptyFileList_IsSkippedWithoutARow()
    {
        using var harness = new CaptureHarness();
        var empty = Reads.AllowFiles() with { FilePaths = [], Content = "[]", Preview = "0 个文件 · " };
        harness.Reader.Fallback = empty;

        harness.Service.OnClipboardUpdate();
        await harness.Service.WaitForIdleAsync(TimeSpan.FromSeconds(5));

        var captured = harness.SingleEvent();
        Assert.Equal(CaptureDisposition.SkippedNoContent, captured.Disposition);
        Assert.Equal(0, harness.Store.GetDiagnostics().ItemCount);
    }

    [Fact]
    public async Task PrivacyRefusalBeatsEveryKind()
    {
        using var harness = new CaptureHarness();
        harness.Reader.Fallback = Reads.Refused();

        harness.Service.OnClipboardUpdate();
        await harness.Service.WaitForIdleAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(CaptureDisposition.SkippedPrivacy, harness.SingleEvent().Disposition);
        Assert.Equal(0, harness.Store.GetDiagnostics().ItemCount);
        Assert.Equal(0, harness.Writer.Writes);
    }

    [Fact]
    public async Task ByteSizeForFileListIsTheUtf8ContentLength()
    {
        using var harness = new CaptureHarness();
        harness.Reader.Fallback = Reads.AllowFiles(@"C:\a\报表.xlsx");

        harness.Service.OnClipboardUpdate();
        await harness.Service.WaitForIdleAsync(TimeSpan.FromSeconds(5));

        var item = harness.Store.GetRecent(1).Single();
        Assert.Equal(Encoding.UTF8.GetByteCount(item.Content!), item.ByteSize);
    }

    [Fact]
    public async Task CopyImageAsync_GoesThroughThePngWriterExactlyOnce()
    {
        using var harness = new CaptureHarness();
        var png = Convert.FromBase64String(OnePixelPng);

        await harness.Service.CopyItemAsync(ClipItemKind.Image, null, png, null);

        // §2.7: the width and height the preview used to be summarised from must
        // not reach the writer at all — the writer is handed bytes and nothing else.
        Assert.Equal(1, harness.Writer.Writes);
        Assert.Equal(1, harness.Writer.PngWrites);
        Assert.Null(harness.Writer.LastPaths);
    }

    [Fact]
    public async Task CopyImageAsync_ReportsAFailedWrite()
    {
        using var harness = new CaptureHarness();
        harness.Writer.Results.Enqueue(new ClipboardWriteResult(false, 10, 10, 0, 5));

        var (result, attempts) = await harness.Service.CopyItemAsync(
            ClipItemKind.Image, null, Convert.FromBase64String(OnePixelPng), null);

        Assert.False(result.Success);
        Assert.Equal(5, result.Error);
        Assert.Equal(1, attempts);
    }

    [Fact]
    public async Task ImagePreview_DescribesVeryTallPicturesInPixels()
    {
        using var harness = new CaptureHarness();
        harness.Reader.Fallback = Reads.AllowImage(width: 20, height: 3000);

        harness.Service.OnClipboardUpdate();
        await harness.Service.WaitForIdleAsync(TimeSpan.FromSeconds(5));

        // A screenshot of a long page: the width must not be dropped from the
        // preview just because one side is unusual.
        Assert.Equal("PNG · 20×3000", harness.Store.GetRecent(1).Single().Preview);
    }

    [Fact]
    public async Task ImageCopy_StoresNoTextContentOfItsOwn()
    {
        using var harness = new CaptureHarness();
        harness.Reader.Fallback = Reads.AllowImage(Convert.FromBase64String(OnePixelPng), 1, 1);

        harness.Service.OnClipboardUpdate();
        await harness.Service.WaitForIdleAsync(TimeSpan.FromSeconds(5));

        var item = harness.Store.GetRecent(1).Single();

        // The row is the PNG and nothing else; the old image summary string was
        // both stored and written to the clipboard, and both are gone.
        Assert.Null(item.Content);
        Assert.NotNull(item.BlobPath);
    }
}
