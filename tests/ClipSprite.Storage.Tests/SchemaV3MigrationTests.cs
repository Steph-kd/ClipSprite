using System.Globalization;
using System.IO;
using Microsoft.Data.Sqlite;
using Xunit;

namespace ClipSprite.Storage.Tests;

/// <summary>
/// §5.9: a v2 database is upgraded in one transaction, and nothing in it is lost.
/// </summary>
public sealed class SchemaV3MigrationTests : IDisposable
{
    private const string V2Schema = """
        CREATE TABLE items (
            id           INTEGER PRIMARY KEY,
            kind         INTEGER NOT NULL,
            content_hash TEXT    NOT NULL,
            preview      TEXT    NOT NULL,
            byte_size    INTEGER NOT NULL,
            blob_path    TEXT    NULL,
            created_at   INTEGER NOT NULL,
            content      TEXT    NULL,
            UNIQUE (kind, content_hash)
        );
        CREATE VIRTUAL TABLE items_fts USING fts5(
            preview,
            content = 'items',
            content_rowid = 'id',
            tokenize = 'trigram'
        );
        CREATE TRIGGER items_ai AFTER INSERT ON items BEGIN
            INSERT INTO items_fts (rowid, preview) VALUES (new.id, new.preview);
        END;
        CREATE TRIGGER items_ad AFTER DELETE ON items BEGIN
            INSERT INTO items_fts (items_fts, rowid, preview) VALUES ('delete', old.id, old.preview);
        END;
        CREATE TRIGGER items_au AFTER UPDATE ON items BEGIN
            INSERT INTO items_fts (items_fts, rowid, preview) VALUES ('delete', old.id, old.preview);
            INSERT INTO items_fts (rowid, preview) VALUES (new.id, new.preview);
        END;
        PRAGMA user_version = 2;
        """;

    private readonly string _directory;
    private readonly string _databasePath;

    public SchemaV3MigrationTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), "clipsprites-migrate-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
        _databasePath = Path.Combine(_directory, "history.db");
    }

    [Fact]
    public void V2DatabaseIsMigratedToVersion3()
    {
        CreateV2Database(withLongContent: false);

        using var store = Open();

        Assert.Equal(3, ReadUserVersion());
        Assert.Contains("search_text", ReadColumns("items"));
        Assert.Equal(2, store.GetRecent(10).Count);
    }

    [Fact]
    public void MigrationKeepsOldRowsReadable()
    {
        CreateV2Database(withLongContent: false);

        using var store = Open();

        var items = store.GetRecent(10);
        Assert.Contains(items, item => item.ContentHash == "old-hash-1" && item.Content == "first body");
        Assert.Contains(items, item => item.ContentHash == "old-hash-2" && item.Content is null);
    }

    [Fact]
    public void MigrationMakesLongContentSearchableAtItsTail()
    {
        CreateV2Database(withLongContent: true);

        using var store = Open();

        // The word sits at scalar 8000 of a 9000-character body; search_text
        // keeps the first 8192, so a v2 row stays findable without the user
        // re-copying it.
        var hits = store.Search("needle", 10);
        Assert.Single(hits);
        Assert.Equal("old-hash-1", hits[0].ContentHash);
    }

    [Fact]
    public void MigrationKeepsPreviewSearchWorking()
    {
        CreateV2Database(withLongContent: false);

        using var store = Open();

        Assert.Single(store.Search("preview-one"));
        Assert.Single(store.Search("preview-two"));
    }

    [Fact]
    public void MigrationLeavesTheFtsIndexAtTheRowCount()
    {
        CreateV2Database(withLongContent: false);

        using var store = Open();

        Assert.Equal(store.GetRecent(10).Count, store.GetDiagnostics().FtsRowCount);
    }

    [Fact]
    public void MigrationAddsTheCreatedAtIndex()
    {
        CreateV2Database(withLongContent: false);

        using var store = Open();

        Assert.Contains("items_created_at", ReadIndexes());
    }

    [Fact]
    public void ReopeningAMigratedDatabaseDoesNothing()
    {
        CreateV2Database(withLongContent: true);

        using (var first = Open())
        {
            Assert.Equal(2, first.GetRecent(10).Count);
        }

        using var second = Open();

        Assert.Equal(3, ReadUserVersion());
        Assert.Equal(2, second.GetRecent(10).Count);
        Assert.Single(second.Search("needle", 10));
    }

    [Fact]
    public void FreshDatabaseStartsAtVersion3WithSearchText()
    {
        using var store = Open();

        Assert.Equal(3, ReadUserVersion());
        Assert.Contains("search_text", ReadColumns("items"));

        var body = new string('q', 50) + " tailneedle";
        store.Upsert(new Core.History.ClipItem(
            0,
            Core.History.ClipItemKind.Text,
            "fresh-hash",
            "summary",
            body.Length,
            null,
            DateTimeOffset.UnixEpoch,
            body));

        Assert.Single(store.Search("tailneedle", 10));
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

    private void CreateV2Database(bool withLongContent)
    {
        using var connection = new SqliteConnection($"Data Source={_databasePath};Pooling=False");
        connection.Open();

        using (var schema = connection.CreateCommand())
        {
            schema.CommandText = V2Schema;
            schema.ExecuteNonQuery();
        }

        var longBody = new string('a', 8000) + "needle" + new string('b', 1000);

        using var insert = connection.CreateCommand();
        insert.CommandText = """
            INSERT INTO items (kind, content_hash, preview, byte_size, blob_path, created_at, content)
            VALUES (0, $hash, $preview, $size, NULL, $created, $content);
            """;
        insert.Parameters.AddWithValue("$hash", "old-hash-1");
        insert.Parameters.AddWithValue("$preview", "preview-one");
        insert.Parameters.AddWithValue("$size", withLongContent ? longBody.Length : 10);
        insert.Parameters.AddWithValue("$created", 1_700_000_000_000L);
        insert.Parameters.AddWithValue("$content", withLongContent ? longBody : "first body");
        insert.ExecuteNonQuery();

        insert.Parameters["$hash"].Value = "old-hash-2";
        insert.Parameters["$preview"].Value = "preview-two";
        insert.Parameters["$size"].Value = 11L;
        insert.Parameters["$created"].Value = 1_700_000_001_000L;
        insert.Parameters["$content"].Value = DBNull.Value;
        insert.ExecuteNonQuery();
    }

    private long ReadUserVersion()
    {
        using var connection = new SqliteConnection($"Data Source={_databasePath};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version;";
        return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private List<string> ReadColumns(string table)
    {
        using var connection = new SqliteConnection($"Data Source={_databasePath};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA table_info(" + table + ");";
        using var reader = command.ExecuteReader();
        var names = new List<string>();
        while (reader.Read())
        {
            names.Add(reader.GetString(1));
        }

        return names;
    }

    private List<string> ReadIndexes()
    {
        using var connection = new SqliteConnection($"Data Source={_databasePath};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA index_list(items);";
        using var reader = command.ExecuteReader();
        var names = new List<string>();
        while (reader.Read())
        {
            names.Add(reader.GetString(1));
        }

        return names;
    }
}
