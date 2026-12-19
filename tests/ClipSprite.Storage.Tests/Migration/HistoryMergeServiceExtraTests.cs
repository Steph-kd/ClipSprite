using ClipSprite.Storage.Migration;
using Microsoft.Data.Sqlite;
using Xunit;

namespace ClipSprite.Storage.Tests.Migration;

/// <summary>Task M2-4F S9: additional plan/merge invariants.</summary>
public sealed class HistoryMergeServiceExtraTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "csmerge2-" + Guid.NewGuid().ToString("N"));

    public HistoryMergeServiceExtraTests() => Directory.CreateDirectory(_root);

    [Fact]
    public void PlanMarksAlreadyMergedWhenNothingNew()
    {
        var src = NewDb("src.db", (0, "a", 1));
        var tgt = NewDb("tgt.db", (0, "a", 1));

        var plan = HistoryMergeService.Plan(src, tgt, retentionCount: 50);
        Assert.True(plan.AlreadyMerged);
        Assert.Equal(0, plan.NewCount);
    }

    [Fact]
    public void PlanExpectedFinalHonoursRetention()
    {
        var src = NewDb("src.db", (0, "n1", 10), (0, "n2", 20), (0, "n3", 30));
        var tgt = NewDb("tgt.db");

        var plan = HistoryMergeService.Plan(src, tgt, retentionCount: 2);
        Assert.Equal(2, plan.ExpectedFinalCount);
        Assert.Equal(3, plan.NewCount);
    }

    [Fact]
    public void MergeWithoutBlobsCopiesNone()
    {
        var src = NewDb("src.db", (0, "text1", 10), (0, "text2", 20));
        var tgt = NewDb("tgt.db");

        var result = HistoryMergeService.Merge(src, tgt, _root, _root, retentionCount: 50);
        Assert.Equal(2, result.Inserted);
        Assert.Equal(0, result.BlobsCopied);
    }

    [Fact]
    public void ArchiveReportIsEmptyWhenAllMovesSucceed()
    {
        var a = Path.Combine(_root, "a.db");
        var b = Path.Combine(_root, "b.db");
        File.WriteAllText(a, "x");
        File.WriteAllText(b, "y");

        var report = HistoryMergeService.ArchiveOccupiedReport(
            [a, b],
            Path.Combine(_root, "archive"),
            (from, to) => File.Move(from, to));

        Assert.Empty(report);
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
        }
    }

    private string NewDb(string name, params (int Kind, string Hash, long Created)[] rows)
    {
        var path = Path.Combine(_root, name);
        using var c = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadWriteCreate,
        }.ToString());
        c.Open();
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
                VALUES ($k, $h, $h, 1, NULL, $c, NULL, '');
                """;
            insert.Parameters.AddWithValue("$k", r.Kind);
            insert.Parameters.AddWithValue("$h", r.Hash);
            insert.Parameters.AddWithValue("$c", r.Created);
            insert.ExecuteNonQuery();
        }

        return path;
    }
}
