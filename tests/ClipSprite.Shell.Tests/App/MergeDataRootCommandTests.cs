using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using ClipSprite.Shell.App;
using ClipSprite.TestSupport;
using Microsoft.Data.Sqlite;
using Xunit;

namespace ClipSprite.Shell.Tests.App;

/// <summary>
/// B-05 (task M2-4F-R2): the <c>--merge-data-root</c> command and the read-only
/// merge plan. Every case runs against real SQLite databases in a throwaway
/// directory; nothing here touches <c>data\</c>.
/// </summary>
public sealed class MergeDataRootCommandTests : IDisposable
{
    // F-1 (M2-4I-R2): per-run scratch directory, not the closed task-m2-4f-r2 tree.
    private readonly string _root = TestWorkspace.NewDirectory("shell", "merge");

    public MergeDataRootCommandTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "source"));
        Directory.CreateDirectory(Path.Combine(_root, "target"));
        Directory.CreateDirectory(Path.Combine(_root, "reports"));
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

    private string SourceRoot => Path.Combine(_root, "source");

    private string TargetRoot => Path.Combine(_root, "target");

    private string ReportPath => Path.Combine(_root, "reports", "merge.json");

    private MergeCommandOptions Options => new(Path.Combine(_root, "out"));

    [Fact]
    public void Merge_plan_reports_already_merged_for_identical_databases()
    {
        CreateDb(Path.Combine(SourceRoot, "history.db"), (0, "a", 1), (1, "b", 2));
        CreateDb(Path.Combine(TargetRoot, "history.db"), (0, "a", 1), (1, "b", 2));

        var report = MergeDataRootCommand.BuildPlanReport(SourceRoot, TargetRoot);

        var json = JsonSerializer.Serialize(report);
        using var document = JsonDocument.Parse(json);
        var plan = document.RootElement.GetProperty("plan");
        Assert.True(plan.GetProperty("alreadyMerged").GetBoolean());
        Assert.Equal(0, plan.GetProperty("newCount").GetInt32());
        Assert.Equal(2, plan.GetProperty("targetCount").GetInt32());
        Assert.Equal(2, plan.GetProperty("duplicateCount").GetInt32());
    }

    [Fact]
    public void Merge_command_requires_three_arguments()
    {
        var code = MergeDataRootCommand.Run([], Options, out var report, out var error);
        Assert.Equal(2, code);
        Assert.Null(report);
        Assert.Equal("usage", error);
        Assert.Equal(
            2,
            MergeDataRootCommand.Run([ReportPath, SourceRoot], Options, out _, out _));

        // The switch itself carries the usage text the command prints.
        Assert.Contains(MergeDataRootCommand.Switch, MergeDataRootCommand.Usage, StringComparison.Ordinal);
    }

    [Fact]
    public void Merge_command_refuses_missing_source()
    {
        CreateDb(Path.Combine(TargetRoot, "history.db"), (0, "a", 1));
        var missing = Path.Combine(_root, "nope");

        var code = MergeDataRootCommand.Run([ReportPath, missing, TargetRoot], Options, out var report, out var error);

        Assert.Equal(3, code);
        Assert.Equal("source-missing", error);
        Assert.Equal(ReportPath, report);
        using var document = JsonDocument.Parse(File.ReadAllText(ReportPath));
        Assert.Equal("source-missing", document.RootElement.GetProperty("status").GetString());
        Assert.False(document.RootElement.GetProperty("archivePerformed").GetBoolean());

        // A data root that exists but has no database is the same failure.
        Directory.CreateDirectory(missing);
        Assert.Equal(3, MergeDataRootCommand.Run([ReportPath, missing, TargetRoot], Options, out _, out var second));
        Assert.Equal("source-missing", second);
    }

    [Fact]
    public void Merge_command_refuses_missing_target()
    {
        CreateDb(Path.Combine(SourceRoot, "history.db"), (0, "a", 1));
        var missing = Path.Combine(_root, "nope");

        var code = MergeDataRootCommand.Run([ReportPath, SourceRoot, missing], Options, out var report, out var error);

        Assert.Equal(3, code);
        Assert.Equal("target-missing", error);
        Assert.Equal(ReportPath, report);
        using var document = JsonDocument.Parse(File.ReadAllText(ReportPath));
        Assert.Equal("target-missing", document.RootElement.GetProperty("status").GetString());
    }

    [Fact]
    public void Merge_plan_never_writes_to_either_database()
    {
        var sourceDb = Path.Combine(SourceRoot, "history.db");
        var targetDb = Path.Combine(TargetRoot, "history.db");
        CreateDb(sourceDb, (0, "a", 1));
        CreateDb(targetDb, (0, "b", 2));

        var sourceBefore = Hash(sourceDb);
        var targetBefore = Hash(targetDb);
        var stampBefore = File.GetLastWriteTimeUtc(targetDb);

        var report = MergeDataRootCommand.BuildPlanReport(SourceRoot, TargetRoot);

        Assert.NotNull(report);
        Assert.Equal(sourceBefore, Hash(sourceDb));
        Assert.Equal(targetBefore, Hash(targetDb));
        Assert.Equal(stampBefore, File.GetLastWriteTimeUtc(targetDb));
        Assert.False(File.Exists(sourceDb + "-wal"));
        Assert.False(File.Exists(targetDb + "-wal"));
    }

    [Fact]
    public void Merge_report_records_target_backup_hashes()
    {
        CreateDb(Path.Combine(SourceRoot, "history.db"), (0, "a", 1), (0, "b", 2));
        CreateDb(Path.Combine(TargetRoot, "history.db"), (0, "old", 0));

        var code = MergeDataRootCommand.Run([ReportPath, SourceRoot, TargetRoot], Options, out var report, out var error);
        Assert.Null(error);
        Assert.Equal(0, code);
        Assert.Equal(ReportPath, report);

        using var document = JsonDocument.Parse(File.ReadAllText(ReportPath));
        var root = document.RootElement;

        // The source was copied first and compared; the merge ran on the copy.
        var t0 = root.GetProperty("t0");
        Assert.True(t0.GetProperty("byteIdentical").GetBoolean());
        Assert.Equal(
            Hash(Path.Combine(SourceRoot, "history.db")),
            t0.GetProperty("sha256").GetProperty("db").GetString());

        // The target's pre-merge bytes live in the backup, hash for hash.
        var backupDir = root.GetProperty("targetBackupDir").GetString();
        Assert.NotNull(backupDir);
        Assert.True(Directory.Exists(backupDir));
        var backupHash = root.GetProperty("targetBackup").GetProperty("sha256").GetProperty("db").GetString();
        var backupFile = Path.Combine(backupDir!, "history.db");
        Assert.True(File.Exists(backupFile));
        Assert.Equal(Hash(backupFile), backupHash);

        // And the merge itself did what the plan said it would.
        Assert.False(root.GetProperty("archivePerformed").GetBoolean());
        Assert.Equal(2, root.GetProperty("result").GetProperty("inserted").GetInt32());
        Assert.Equal("ok", root.GetProperty("integrityCheck").GetString());
        Assert.Equal(3, root.GetProperty("targetAfter").GetProperty("count").GetInt32());
    }

    // --- B-05-R1 (2026-11-20): blob rows must resolve against the SOURCE root ---

    [Fact]
    public void Merging_a_source_with_a_blob_copies_the_blob()
    {
        const string relative = @"blobs\ab\blob-one.png";
        var sourceBlob = Path.Combine(SourceRoot, "blobs", "ab", "blob-one.png");
        Directory.CreateDirectory(Path.GetDirectoryName(sourceBlob)!);
        File.WriteAllBytes(sourceBlob, [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x42]);

        CreateDbWithBlobs(Path.Combine(SourceRoot, "history.db"), (2, "img-1", 10, relative));
        CreateDb(Path.Combine(TargetRoot, "history.db"));

        var sourceDbHashBefore = Hash(Path.Combine(SourceRoot, "history.db"));
        var sourceBlobHashBefore = Hash(sourceBlob);

        var code = MergeDataRootCommand.Run([ReportPath, SourceRoot, TargetRoot], Options, out var report, out var error);
        Assert.Null(error);
        Assert.Equal(0, code);
        Assert.Equal(ReportPath, report);

        using var document = JsonDocument.Parse(File.ReadAllText(ReportPath));
        var root = document.RootElement;
        Assert.Equal(1, root.GetProperty("result").GetProperty("inserted").GetInt32());
        Assert.True(root.GetProperty("result").GetProperty("blobsCopied").GetInt32() >= 1);
        Assert.Equal("ok", root.GetProperty("integrityCheck").GetString());
        Assert.Equal(1, root.GetProperty("targetAfter").GetProperty("count").GetInt32());

        var targetBlob = Path.Combine(TargetRoot, "blobs", "ab", "blob-one.png");
        Assert.True(File.Exists(targetBlob), "the blob must land under the target data root");
        Assert.Equal(sourceBlobHashBefore, Hash(targetBlob));

        // The source is read, never written: db and blob keep their bytes.
        Assert.Equal(sourceDbHashBefore, Hash(Path.Combine(SourceRoot, "history.db")));
        Assert.Equal(sourceBlobHashBefore, Hash(sourceBlob));
    }

    [Fact]
    public void Merging_a_source_with_a_missing_blob_fails_and_rolls_back()
    {
        const string relative = @"blobs\cd\absent.png";
        CreateDbWithBlobs(Path.Combine(SourceRoot, "history.db"), (2, "img-2", 11, relative));
        CreateDb(Path.Combine(TargetRoot, "history.db"), (0, "old", 0));

        var sourceDbHashBefore = Hash(Path.Combine(SourceRoot, "history.db"));
        var targetDbHashBefore = Hash(Path.Combine(TargetRoot, "history.db"));

        var code = MergeDataRootCommand.Run([ReportPath, SourceRoot, TargetRoot], Options, out var report, out var error);

        Assert.Equal(6, code);
        Assert.Null(report);
        Assert.NotNull(error);
        Assert.Contains("blob-missing", error, StringComparison.Ordinal);
        var failureLog = ReportPath + ".error.txt";
        Assert.True(File.Exists(failureLog));
        Assert.Contains("blob-missing", File.ReadAllText(failureLog), StringComparison.Ordinal);

        // The transaction rolled back and the source was never written.
        Assert.Equal(targetDbHashBefore, Hash(Path.Combine(TargetRoot, "history.db")));
        Assert.Equal(sourceDbHashBefore, Hash(Path.Combine(SourceRoot, "history.db")));
        Assert.False(File.Exists(Path.Combine(TargetRoot, "blobs", "cd", "absent.png")));
    }

    [Fact]
    public void A_blob_path_that_escapes_the_source_root_is_rejected()
    {
        // The file exists, but one level above the source root: it must not be copied.
        var outside = Path.Combine(_root, "outside.png");
        File.WriteAllBytes(outside, [1, 2, 3, 4]);
        CreateDbWithBlobs(Path.Combine(SourceRoot, "history.db"), (2, "img-3", 12, @"..\outside.png"));
        CreateDb(Path.Combine(TargetRoot, "history.db"), (0, "old", 0));

        var code = MergeDataRootCommand.Run([ReportPath, SourceRoot, TargetRoot], Options, out var report, out var error);

        Assert.Equal(6, code);
        Assert.Null(report);
        Assert.NotNull(error);
        Assert.Contains("blob-outside-source", error, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(TargetRoot, "outside.png")));
    }

    // ------------------------------------------------------------------

    private static string Hash(string path)
    {
        // SQLite's pool keeps the file open; read it the way the command does.
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    private static void CreateDbWithBlobs(string path, params (int Kind, string Hash, long Created, string? BlobPath)[] rows)
    {
        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Private,
        };

        using var connection = new SqliteConnection(builder.ToString());
        connection.Open();
        using (var schema = connection.CreateCommand())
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

        foreach (var row in rows)
        {
            using var insert = connection.CreateCommand();
            insert.CommandText = """
                INSERT INTO items (kind, content_hash, preview, byte_size, blob_path, created_at, content, search_text)
                VALUES ($k, $h, $h, 9, $b, $c, NULL, '');
                """;
            insert.Parameters.AddWithValue("$k", row.Kind);
            insert.Parameters.AddWithValue("$h", row.Hash);
            insert.Parameters.AddWithValue("$b", (object?)row.BlobPath ?? DBNull.Value);
            insert.Parameters.AddWithValue("$c", row.Created);
            insert.ExecuteNonQuery();
        }

        SqliteConnection.ClearAllPools();
    }

    private static void CreateDb(string path, params (int Kind, string Hash, long Created)[] rows)
    {
        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Private,
        };

        using var connection = new SqliteConnection(builder.ToString());
        connection.Open();
        using (var schema = connection.CreateCommand())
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

        foreach (var row in rows)
        {
            using var insert = connection.CreateCommand();
            insert.CommandText = """
                INSERT INTO items (kind, content_hash, preview, byte_size, blob_path, created_at, content, search_text)
                VALUES ($k, $h, $h, 1, NULL, $c, NULL, '');
                """;
            insert.Parameters.AddWithValue("$k", row.Kind);
            insert.Parameters.AddWithValue("$h", row.Hash);
            insert.Parameters.AddWithValue("$c", row.Created);
            insert.ExecuteNonQuery();
        }

        // Drop the pooled handle before the command's exclusive-open check runs:
        // in-process pooling would otherwise look like a running instance.
        SqliteConnection.ClearAllPools();
    }
}
