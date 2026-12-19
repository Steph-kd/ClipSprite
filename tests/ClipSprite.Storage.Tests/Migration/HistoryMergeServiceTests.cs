using ClipSprite.Storage.Migration;
using Microsoft.Data.Sqlite;
using Xunit;

namespace ClipSprite.Storage.Tests.Migration;

/// <summary>Task M2-4F S9: history merge plan/merge behaviour.</summary>
public sealed class HistoryMergeServiceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "csmerge-" + Guid.NewGuid().ToString("N"));

    public HistoryMergeServiceTests() => Directory.CreateDirectory(_root);

    [Fact]
    public void MergePlanDeduplicatesByKindAndHash()
    {
        // (0,a) exists in both: it is a duplicate; (1,b) is new. The source
        // cannot itself hold two identical keys (UNIQUE(kind,content_hash)).
        var src = NewDb("src.db", (0, "a", 1), (1, "b", 3));
        var tgt = NewDb("tgt.db", (0, "a", 1));

        var plan = HistoryMergeService.Plan(src, tgt, retentionCount: 50);
        Assert.Equal(2, plan.SourceCount);
        Assert.Equal(1, plan.NewCount);   // (1,b)
        Assert.Equal(1, plan.DuplicateCount); // (0,a)
        Assert.False(plan.AlreadyMerged);
    }

    [Fact]
    public void MergePreservesCreatedAt()
    {
        var src = NewDb("src.db", (2, "x", 40));
        var tgt = NewDb("tgt.db");

        HistoryMergeService.Merge(src, tgt, _root + "/src", _root + "/tgt", retentionCount: 50);

        using var c = Open(tgt);
        var created = c.CreateCommand();
        created.CommandText = "SELECT created_at FROM items WHERE content_hash='x';";
        Assert.Equal(40L, Convert.ToInt64(created.ExecuteScalar()));
    }

    [Fact]
    public void MergeCopiesBlobs()
    {
        Directory.CreateDirectory(Path.Combine(_root, "src", "blobs", "aa"));
        File.WriteAllBytes(Path.Combine(_root, "src", "blobs", "aa", "h.png"), [1, 2, 3]);
        var src = NewDbWithBlob("src.db", (1, "img", 10, "blobs\\aa\\h.png"));
        var tgt = NewDb("tgt.db");

        var result = HistoryMergeService.Merge(src, tgt, _root + "/src", _root + "/tgt", retentionCount: 50);

        Assert.Equal(1, result.BlobsCopied);
        Assert.True(File.Exists(Path.Combine(_root, "tgt", "blobs", "aa", "h.png")));
    }

    [Fact]
    public void MergeIsIdempotent()
    {
        var src = NewDb("src.db", (0, "a", 1), (0, "b", 2));
        var tgt = NewDb("tgt.db");

        HistoryMergeService.Merge(src, tgt, _root, _root, retentionCount: 50);
        var second = HistoryMergeService.Merge(src, tgt, _root, _root, retentionCount: 50);

        Assert.True(second.NoOp);
        Assert.Equal(0, second.Inserted);
        using var c = Open(tgt);
        var count = c.CreateCommand();
        count.CommandText = "SELECT COUNT(*) FROM items;";
        Assert.Equal(2L, Convert.ToInt64(count.ExecuteScalar()));
    }

    [Fact]
    public void MergeAppliesRetention()
    {
        // Target has 3 old rows; source brings 3 new ones; retention 4 keeps the
        // 3 new + 1 newest of the old, trimming 2 target-only ids.
        var tgt = NewDb(
            "tgt.db",
            (0, "old1", 10), (0, "old2", 20), (0, "old3", 30));
        var src = NewDb(
            "src.db",
            (0, "new1", 40), (0, "new2", 50), (0, "new3", 60));

        var result = HistoryMergeService.Merge(src, tgt, _root, _root, retentionCount: 4);

        Assert.Equal(3, result.Inserted);
        Assert.Equal(2, result.Trimmed);
        Assert.Equal(2, result.TrimmedIds.Count);
        using var c = Open(tgt);
        var count = c.CreateCommand();
        count.CommandText = "SELECT COUNT(*) FROM items;";
        Assert.Equal(4L, Convert.ToInt64(count.ExecuteScalar()));
    }

    [Fact]
    public void MergeRollsBackOnFailure()
    {
        // A referenced blob that does not exist must abort and roll back.
        var src = NewDbWithBlob("src.db", (1, "img", 10, "blobs\\missing.png"));
        var tgt = NewDb("tgt.db", (0, "existing", 5));

        Assert.ThrowsAny<Exception>(() =>
            HistoryMergeService.Merge(src, tgt, _root + "/src", _root + "/tgt", retentionCount: 50));

        using var c = Open(tgt);
        var count = c.CreateCommand();
        count.CommandText = "SELECT COUNT(*) FROM items;";
        Assert.Equal(1L, Convert.ToInt64(count.ExecuteScalar()));
    }

    [Fact]
    public void MergeReportsOccupiedArchiveItems()
    {
        var occupied = Path.Combine(_root, "busy.db");
        var free = Path.Combine(_root, "free.db");
        File.WriteAllText(occupied, "x");
        File.WriteAllText(free, "y");

        var report = HistoryMergeService.ArchiveOccupiedReport(
            [occupied, free],
            Path.Combine(_root, "archive"),
            (from, to) =>
            {
                if (from == occupied)
                {
                    throw new IOException("locked");
                }

                File.Move(from, to);
            });

        Assert.Single(report);
        Assert.Contains("因被占用未归档：", report[0]);
        Assert.Contains("busy.db", report[0]);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
            // best effort
        }
    }

    private string NewDbWithBlob(string name, params (int Kind, string Hash, long Created, string? Blob)[] rows)
        => NewDbCore(name, rows);

    private string NewDb(string name, params (int Kind, string Hash, long Created)[] rows)
        => NewDbCore(name, rows.Select(r => (r.Kind, r.Hash, r.Created, (string?)null)).ToArray());

    private string NewDbCore(string name, (int Kind, string Hash, long Created, string? Blob)[] rows)
    {
        var path = Path.Combine(_root, name);
        using var c = Open(path);
        using (var schema = c.CreateCommand())
        {
            schema.CommandText = """
                CREATE TABLE items (
                    id INTEGER PRIMARY KEY,
                    kind INTEGER NOT NULL,
                    content_hash TEXT NOT NULL,
                    preview TEXT NOT NULL,
                    byte_size INTEGER NOT NULL,
                    blob_path TEXT NULL,
                    created_at INTEGER NOT NULL,
                    content TEXT NULL,
                    search_text TEXT NOT NULL DEFAULT '',
                    UNIQUE (kind, content_hash));
                """;
            schema.ExecuteNonQuery();
        }

        foreach (var r in rows)
        {
            using var insert = c.CreateCommand();
            insert.CommandText = """
                INSERT INTO items (kind, content_hash, preview, byte_size, blob_path, created_at, content, search_text)
                VALUES ($k, $h, $h, 1, $b, $c, NULL, '');
                """;
            insert.Parameters.AddWithValue("$k", r.Kind);
            insert.Parameters.AddWithValue("$h", r.Hash);
            insert.Parameters.AddWithValue("$b", (object?)r.Blob ?? DBNull.Value);
            insert.Parameters.AddWithValue("$c", r.Created);
            insert.ExecuteNonQuery();
        }

        return path;
    }

    private static SqliteConnection Open(string path)
    {
        var c = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadWriteCreate,
        }.ToString());
        c.Open();
        return c;
    }
}
