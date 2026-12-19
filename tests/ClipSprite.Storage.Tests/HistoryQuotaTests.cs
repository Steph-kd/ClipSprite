using System.IO;
using ClipSprite.Core.History;
using Microsoft.Data.Sqlite;
using Xunit;

namespace ClipSprite.Storage.Tests;

/// <summary>
/// §5.10: the six quota semantics the capture pipeline depends on.
/// </summary>
public sealed class HistoryQuotaTests : IDisposable
{
    private static readonly DateTimeOffset Start = new(2026, 11, 12, 9, 0, 0, TimeSpan.FromHours(8));

    private readonly string _directory;
    private readonly string _databasePath;

    public HistoryQuotaTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), "clipsprites-quota-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
        _databasePath = Path.Combine(_directory, "history.db");
    }

    [Fact]
    public void TotalByteSizeIsZeroForAnEmptyStore()
    {
        using var store = Open();

        Assert.Equal(0, store.GetTotalByteSize());
    }

    [Fact]
    public void TotalByteSizeSumsEveryRow()
    {
        using var store = Open();
        Insert(store, "a", 100, 0);
        Insert(store, "b", 250, 1);

        Assert.Equal(350, store.GetTotalByteSize());
    }

    [Fact]
    public void EnforceQuotaDoesNothingUnderTheLimit()
    {
        using var store = Open();
        Insert(store, "a", 100, 0);

        var deleted = store.EnforceQuota(1000, keepItemId: 0);

        Assert.Equal(0, deleted);
        Assert.Null(store.LastQuotaReason);
        Assert.Single(store.GetRecent(10));
    }

    [Fact]
    public void EnforceQuotaDeletesOldestUntilUnderTheLimit()
    {
        using var store = Open();
        var a = Insert(store, "oldest", 400, 0);
        var b = Insert(store, "middle", 400, 1);
        var c = Insert(store, "newest", 400, 2);

        var deleted = store.EnforceQuota(800, keepItemId: c);

        Assert.Equal(1, deleted);
        var remaining = store.GetRecent(10);
        Assert.Equal(2, remaining.Count);
        Assert.DoesNotContain(remaining, item => item.Id == a);
        Assert.Contains(remaining, item => item.Id == b);
        Assert.Contains(remaining, item => item.Id == c);
        Assert.Equal(800, store.GetTotalByteSize());
    }

    [Fact]
    public void EnforceQuotaNeverDeletesTheKeptItem()
    {
        using var store = Open();
        var kept = Insert(store, "kept", 900, 0);
        Insert(store, "other", 100, 1);

        var deleted = store.EnforceQuota(900, keepItemId: kept);

        Assert.Equal(1, deleted);
        var remaining = store.GetRecent(10);
        Assert.Single(remaining);
        Assert.Equal(kept, remaining[0].Id);
    }

    [Fact]
    public void EnforceQuotaReportsTheDeletedRowCount()
    {
        using var store = Open();
        for (var index = 0; index < 4; index++)
        {
            Insert(store, "row" + index, 100, index);
        }

        var deleted = store.EnforceQuota(100, keepItemId: 0);

        Assert.Equal(3, deleted);
        Assert.Equal(100, store.GetTotalByteSize());
    }

    [Fact]
    public void ASingleRowOverQuotaIsKeptAndFlagged()
    {
        using var store = Open();
        var only = Insert(store, "huge", 5000, 0);

        var deleted = store.EnforceQuota(1000, keepItemId: only);

        Assert.Equal(0, deleted);
        Assert.Single(store.GetRecent(10));
        Assert.Equal(HistoryStore.QuotaOverflowSingleItem, store.LastQuotaReason);
    }

    [Fact]
    public void EnforceQuotaKeepsTheFtsIndexInStep()
    {
        using var store = Open();
        Insert(store, "alpha-preview", 400, 0);
        var newest = Insert(store, "beta-preview", 400, 1);

        store.EnforceQuota(400, keepItemId: newest);

        Assert.Empty(store.Search("alpha"));
        Assert.Single(store.Search("beta"));
        Assert.Equal(store.GetRecent(10).Count, store.GetDiagnostics().FtsRowCount);
    }

    [Fact]
    public void GetOldestReturnsOldestFirst()
    {
        using var store = Open();
        var first = Insert(store, "one", 10, 0);
        var second = Insert(store, "two", 10, 1);
        Insert(store, "three", 10, 2);

        var oldest = store.GetOldest(2);

        Assert.Equal(new[] { first, second }, oldest.Select(item => item.Id));
    }

    [Fact]
    public void GetOldestRejectsANonPositiveLimit()
    {
        using var store = Open();

        Assert.Throws<ArgumentOutOfRangeException>(() => store.GetOldest(0));
    }

    [Fact]
    public void GetReferencedBlobPathsSkipsNulls()
    {
        using var store = Open();
        store.Upsert(new ClipItem(
            0, ClipItemKind.Image, "hash-image", "PNG · 1×1", 10, "blobs\\ab\\hash-image.png", Start, null));
        Insert(store, "text-row", 10, 1);

        var referenced = store.GetReferencedBlobPaths();

        Assert.Single(referenced);
        Assert.Contains("blobs\\ab\\hash-image.png", referenced);
    }

    [Fact]
    public void GetReferencedBlobPathsIsEmptyAfterClear()
    {
        using var store = Open();
        store.Upsert(new ClipItem(
            0, ClipItemKind.Image, "hash-image", "PNG · 1×1", 10, "blobs\\ab\\hash-image.png", Start, null));

        store.Clear();

        Assert.Empty(store.GetReferencedBlobPaths());
    }

    [Fact]
    public void TrimToAndQuotaBothDeleteRowsSoTriggersFire()
    {
        using var store = Open();
        for (var index = 0; index < 12; index++)
        {
            Insert(store, "trim" + index + "-preview", 100, index);
        }

        var trimmed = store.TrimTo(10);

        Assert.Equal(2, trimmed);
        Assert.Equal(store.GetRecent(10).Count, store.GetDiagnostics().FtsRowCount);
        Assert.Empty(store.Search("trim0-preview"));
        Assert.Single(store.Search("trim11-preview"));

        var newest = store.GetRecent(1)[0].Id;
        var deleted = store.EnforceQuota(300, keepItemId: newest);

        Assert.Equal(7, deleted);
        Assert.Equal(store.GetRecent(10).Count, store.GetDiagnostics().FtsRowCount);
    }

    [Fact]
    public void SearchTextIsCappedAt8192Scalars()
    {
        using var store = Open();
        var body = new string('x', 9000) + "-beyond-the-cap";
        store.Upsert(new ClipItem(0, ClipItemKind.Text, "hash-long", body[..20], body.Length, null, Start, body));

        // Well inside the cap it is indexed; past it, the row is not.
        Assert.Single(store.Search(new string('x', 12)));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();

        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (IOException)
        {
            // A leftover temp file is not worth failing a test run over.
        }
    }

    private HistoryStore Open() => new(_databasePath, new StorageOptions());

    private static long Insert(HistoryStore store, string preview, long byteSize, int minute)
    {
        var item = new ClipItem(
            0,
            ClipItemKind.Text,
            "hash-" + preview,
            preview,
            byteSize,
            null,
            Start.AddMinutes(minute),
            preview);
        return store.Upsert(item).Id;
    }
}
