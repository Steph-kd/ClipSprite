using System.IO;
using ClipSprite.Storage;
using Xunit;

namespace ClipSprite.Storage.Tests;

/// <summary>
/// §5.9: content-addressed blobs, always addressed by a path relative to the
/// data root.
/// </summary>
public sealed class BlobStoreTests : IDisposable
{
    private readonly string _root;
    private readonly BlobStore _blobs;

    public BlobStoreTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "clipsprites-blobs-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        _blobs = new BlobStore(Path.Combine(_root, BlobStore.BlobsFolder));
    }

    [Fact]
    public void Write_ReturnsPathRelativeToTheDataRoot()
    {
        var relative = _blobs.Write([1, 2, 3], "abc123", "png");

        Assert.StartsWith("blobs\\", relative, StringComparison.Ordinal);
        Assert.EndsWith(".png", relative, StringComparison.Ordinal);
        Assert.DoesNotContain(":", relative, StringComparison.Ordinal);
        Assert.DoesNotContain(_root, relative, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("abc123", relative, StringComparison.Ordinal);
    }

    [Fact]
    public void Write_FansOutIntoTwoCharacterFolders()
    {
        var relative = _blobs.Write([1, 2, 3], "deadbeef", "png");

        // blobs\de\deadbeef.png
        var parts = relative.Split('\\');
        Assert.Equal(3, parts.Length);
        Assert.Equal("blobs", parts[0]);
        Assert.Equal("de", parts[1]);
        Assert.Equal("deadbeef.png", parts[2]);
    }

    [Fact]
    public void Write_IsIdempotentForTheSameHash()
    {
        var first = _blobs.Write([1, 2, 3], "samehash", "png");
        var second = _blobs.Write([1, 2, 3], "samehash", "png");

        Assert.Equal(first, second);
        Assert.Equal([1, 2, 3], File.ReadAllBytes(_blobs.AbsolutePath(_root, first)));
    }

    [Fact]
    public void Write_AndAbsolutePath_Agree()
    {
        var relative = _blobs.Write([9, 9], "cafebabe", "png");

        var absolute = _blobs.AbsolutePath(_root, relative);

        Assert.True(File.Exists(absolute));
        Assert.StartsWith(_root, absolute, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Exists_IsFalseUntilWritten()
    {
        Assert.False(_blobs.Exists(_root, "blobs\\zz\\missing.png"));

        var relative = _blobs.Write([1], "written", "png");
        Assert.True(_blobs.Exists(_root, relative));
    }

    [Fact]
    public void Delete_RemovesTheFile()
    {
        var relative = _blobs.Write([4, 5, 6], "gone", "png");

        _blobs.Delete(_root, relative);

        Assert.False(_blobs.Exists(_root, relative));
    }

    [Fact]
    public void Delete_OfAMissingFile_DoesNotThrow()
    {
        _blobs.Delete(_root, "blobs\\00\\never-existed.png");
    }

    [Fact]
    public void WriteThumbnail_LandsInTheThumbsFolder()
    {
        var relative = _blobs.WriteThumbnail([7, 7, 7], "thumbhash");

        Assert.Equal("blobs\\thumbs\\thumbhash.png", relative);
        Assert.True(_blobs.Exists(_root, relative));
    }

    [Fact]
    public void DeleteOrphans_RemovesBlobsNobodyReferences()
    {
        var kept = _blobs.Write([1], "kept", "png");
        var orphan = _blobs.Write([2], "orphan", "png");

        var deleted = _blobs.DeleteOrphans(_root, new HashSet<string>([kept], StringComparer.OrdinalIgnoreCase));

        Assert.Equal(1, deleted);
        Assert.True(_blobs.Exists(_root, kept));
        Assert.False(_blobs.Exists(_root, orphan));
    }

    [Fact]
    public void DeleteOrphans_RemovesThumbnailsWhoseOriginalIsGone()
    {
        var original = _blobs.Write([1], "withthumb", "png");
        var thumb = _blobs.WriteThumbnail([1], "withthumb");

        var deleted = _blobs.DeleteOrphans(_root, new HashSet<string>(StringComparer.OrdinalIgnoreCase));

        Assert.Equal(2, deleted);
        Assert.False(_blobs.Exists(_root, original));
        Assert.False(_blobs.Exists(_root, thumb));
    }

    [Fact]
    public void DeleteOrphans_KeepsTheThumbnailOfAReferencedBlob()
    {
        var original = _blobs.Write([1], "survivor", "png");
        var thumb = _blobs.WriteThumbnail([1], "survivor");

        var deleted = _blobs.DeleteOrphans(
            _root,
            new HashSet<string>([original], StringComparer.OrdinalIgnoreCase));

        Assert.Equal(0, deleted);
        Assert.True(_blobs.Exists(_root, original));
        Assert.True(_blobs.Exists(_root, thumb));
    }

    [Fact]
    public void DeleteOrphans_ReturnsZeroForAnEmptyStore()
    {
        Assert.Equal(0, _blobs.DeleteOrphans(_root, new HashSet<string>()));
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
            // A leftover temp file is not worth failing a test run over.
        }
    }
}
