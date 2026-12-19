using System.Security.Cryptography;
using SkiaSharp;
using Xunit;

namespace ClipSprite.Sprites.Tests;

public sealed class CustomSpriteStoreTests
{
    [Fact]
    public void Import_Png_StoresTheBlobAndOneManifestEntry()
    {
        using var scratch = TempDirectory.Create();
        var source = WriteSource(scratch, "holiday.png", TestAssets.CreatePng());

        var result = new CustomSpriteStore().Import(source, scratch.Path);

        Assert.True(result.IsAccepted, result.Reason);
        Assert.False(result.Reused);

        var sprite = result.Sprite!;
        Assert.Equal(SpriteSourceKind.CustomImage, sprite.Kind);
        Assert.True(sprite.IsCustom);
        Assert.True(File.Exists(sprite.PayloadPath));

        var manifest = CustomSpriteStore.ReadManifest(scratch.Path);
        var entry = Assert.Single(manifest.Entries);
        Assert.Equal(sprite.Id, entry.Id);
        Assert.Equal("holiday.png", entry.SourceName);
        Assert.Equal(64, entry.Width);
        Assert.Equal(64, entry.Height);
        Assert.Equal(1, entry.FrameCount);
    }

    [Fact]
    public void Import_NamesTheBlobAfterItsContent()
    {
        using var scratch = TempDirectory.Create();
        var bytes = TestAssets.CreatePng();
        var source = WriteSource(scratch, "whatever.PNG", bytes);

        var result = new CustomSpriteStore().Import(source, scratch.Path);

        var expectedHash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        var entry = Assert.Single(CustomSpriteStore.ReadManifest(scratch.Path).Entries);

        Assert.Equal(expectedHash, entry.Sha256);
        Assert.Equal(expectedHash[..CustomSpriteStore.IdHashLength] + ".png", entry.FileName);
        Assert.Equal("custom-" + expectedHash[..CustomSpriteStore.IdHashLength], entry.Id);
        Assert.Equal(
            Path.Combine(CustomSpriteStore.CustomDirectory(scratch.Path), entry.FileName),
            result.Sprite!.PayloadPath);
    }

    [Fact]
    public void Import_TheSameContentTwice_ReusesTheBlobAndAddsNoSecondEntry()
    {
        using var scratch = TempDirectory.Create();
        var bytes = TestAssets.CreatePng();
        var store = new CustomSpriteStore();

        var first = store.Import(WriteSource(scratch, "one.png", bytes), scratch.Path);
        var second = store.Import(WriteSource(scratch, "two.png", bytes), scratch.Path);

        Assert.True(first.IsAccepted && second.IsAccepted);
        Assert.False(first.Reused);
        Assert.True(second.Reused);
        Assert.Equal(first.Sprite!.PayloadPath, second.Sprite!.PayloadPath);

        Assert.Single(CustomSpriteStore.ReadManifest(scratch.Path).Entries);
        Assert.Single(Directory.GetFiles(CustomSpriteStore.CustomDirectory(scratch.Path), "*.png"));
    }

    [Fact]
    public void Import_DifferentContent_WritesASecondBlob()
    {
        using var scratch = TempDirectory.Create();
        var store = new CustomSpriteStore();

        store.Import(WriteSource(scratch, "a.png", TestAssets.CreatePng()), scratch.Path);
        store.Import(WriteSource(scratch, "b.webp", TestAssets.CreateWebp()), scratch.Path);

        Assert.Equal(2, CustomSpriteStore.ReadManifest(scratch.Path).Entries.Count);
        Assert.Equal(2, CountBlobs(scratch));
    }

    [Fact]
    public void Import_AnimatedGif_RecordsEveryFrame()
    {
        using var scratch = TempDirectory.Create();
        var source = WriteSource(scratch, "party.gif", TestAssets.CreateAnimatedGif());

        var result = new CustomSpriteStore().Import(source, scratch.Path);

        Assert.True(result.IsAccepted, result.Reason);
        var entry = Assert.Single(CustomSpriteStore.ReadManifest(scratch.Path).Entries);
        Assert.Equal(3, entry.FrameCount);
        Assert.EndsWith(".gif", entry.FileName);
    }

    [Fact]
    public void Import_RecordsWhenItHappened()
    {
        using var scratch = TempDirectory.Create();
        var before = DateTimeOffset.UtcNow.AddSeconds(-1);

        new CustomSpriteStore().Import(WriteSource(scratch, "a.png", TestAssets.CreatePng()), scratch.Path);

        var entry = Assert.Single(CustomSpriteStore.ReadManifest(scratch.Path).Entries);
        Assert.InRange(entry.ImportedAtUtc, before, DateTimeOffset.UtcNow.AddSeconds(1));
    }

    [Fact]
    public void Import_MissingSource_IsRejectedAndWritesNothing()
    {
        using var scratch = TempDirectory.Create();

        var result = new CustomSpriteStore().Import(Path.Combine(scratch.Path, "nope.png"), scratch.Path);

        Assert.False(result.IsAccepted);
        Assert.Equal("source-missing", result.Reason);
        AssertNothingWritten(scratch);
    }

    [Fact]
    public void Import_BlankSource_IsRejectedAndWritesNothing()
    {
        using var scratch = TempDirectory.Create();

        var result = new CustomSpriteStore().Import("   ", scratch.Path);

        Assert.False(result.IsAccepted);
        Assert.Equal("source-missing", result.Reason);
        AssertNothingWritten(scratch);
    }

    [Fact]
    public void Import_EmptyFile_IsRejectedAndWritesNothing()
    {
        using var scratch = TempDirectory.Create();
        var source = WriteSource(scratch, "empty.png", []);

        var result = new CustomSpriteStore().Import(source, scratch.Path);

        Assert.False(result.IsAccepted);
        Assert.Equal("source-empty", result.Reason);
        AssertNothingWritten(scratch);
    }

    [Fact]
    public void Import_NotAnImage_IsRejectedAndWritesNothing()
    {
        using var scratch = TempDirectory.Create();
        var source = WriteSource(scratch, "notes.png", "this is not a picture"u8.ToArray());

        var result = new CustomSpriteStore().Import(source, scratch.Path);

        Assert.False(result.IsAccepted);
        Assert.StartsWith("decode-failed:", result.Reason!);
        AssertNothingWritten(scratch);
    }

    [Fact]
    public void Import_FileAboveTheSizeLimit_IsRejectedAndWritesNothing()
    {
        using var scratch = TempDirectory.Create();
        var source = Path.Combine(scratch.Path, "huge.png");
        File.WriteAllBytes(source, new byte[CustomSpriteStore.MaxFileBytes + 1]);

        var result = new CustomSpriteStore().Import(source, scratch.Path);

        Assert.False(result.IsAccepted);
        Assert.StartsWith("file-too-large:", result.Reason!);
        AssertNothingWritten(scratch);
    }

    [Fact]
    public void Import_ImageWiderThanTheSideLimit_IsRejectedAndWritesNothing()
    {
        using var scratch = TempDirectory.Create();
        var source = WriteSource(scratch, "wide.png", CreatePngOfSize(CustomSpriteStore.MaxSidePx + 64, 8));

        var result = new CustomSpriteStore().Import(source, scratch.Path);

        Assert.False(result.IsAccepted);
        AssertNothingWritten(scratch);
    }

    [Fact]
    public void ReadManifest_UnreadableFile_IsMovedAsideRatherThanOverwritten()
    {
        using var scratch = TempDirectory.Create();
        Directory.CreateDirectory(CustomSpriteStore.CustomDirectory(scratch.Path));
        File.WriteAllText(CustomSpriteStore.ManifestPath(scratch.Path), "{ this is not json");

        var manifest = CustomSpriteStore.ReadManifest(scratch.Path);

        Assert.Empty(manifest.Entries);
        Assert.False(File.Exists(CustomSpriteStore.ManifestPath(scratch.Path)));

        var setAside = Directory.GetFiles(
            CustomSpriteStore.CustomDirectory(scratch.Path),
            "manifest.corrupt-*.json");
        Assert.Single(setAside);

        // And importing still works afterwards.
        var result = new CustomSpriteStore().Import(
            WriteSource(scratch, "after.png", TestAssets.CreatePng()),
            scratch.Path);
        Assert.True(result.IsAccepted, result.Reason);
    }

    [Fact]
    public void ListCustom_ReturnsWhatWasImported()
    {
        using var scratch = TempDirectory.Create();
        var result = new CustomSpriteStore().Import(
            WriteSource(scratch, "list-me.png", TestAssets.CreatePng()),
            scratch.Path);

        var listed = Assert.Single(CustomSpriteStore.ListCustom(scratch.Path));

        Assert.Equal(result.Sprite!.Id, listed.Id);
        Assert.Equal("list-me.png", listed.DisplayName);
        Assert.Equal(SpriteSourceKind.CustomImage, listed.Kind);
    }

    [Fact]
    public void ListCustom_SkipsAnEntryWhoseBlobIsGone()
    {
        using var scratch = TempDirectory.Create();
        var result = new CustomSpriteStore().Import(
            WriteSource(scratch, "vanishing.png", TestAssets.CreatePng()),
            scratch.Path);

        File.Delete(result.Sprite!.PayloadPath);

        Assert.Empty(CustomSpriteStore.ListCustom(scratch.Path));
        // The manifest row itself is left alone: the user's record is not ours
        // to prune just because a file disappeared.
        Assert.Single(CustomSpriteStore.ReadManifest(scratch.Path).Entries);
    }

    private static void AssertNothingWritten(TempDirectory scratch) =>
        Assert.False(Directory.Exists(Path.Combine(scratch.Path, "sprites")));

    /// <summary>Blobs only: the manifest lives in the same directory and is not one.</summary>
    private static int CountBlobs(TempDirectory scratch) =>
        Directory.GetFiles(CustomSpriteStore.CustomDirectory(scratch.Path), "*", SearchOption.TopDirectoryOnly)
            .Count(path => !string.Equals(
                Path.GetFileName(path),
                "manifest.json",
                StringComparison.OrdinalIgnoreCase));

    private static string WriteSource(TempDirectory scratch, string name, byte[] bytes)
    {
        var path = Path.Combine(scratch.Path, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static byte[] CreatePngOfSize(int width, int height)
    {
        using var bitmap = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Transparent);
            using var paint = new SKPaint { Color = SKColors.Blue };
            canvas.DrawRect(0, 0, width, height, paint);
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100)
            ?? throw new InvalidOperationException("SkiaSharp refused to encode the fixture.");
        return data.ToArray();
    }
}
