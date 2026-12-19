using System.IO;
using System.Text;
using ClipSprite.Core.Clipboard;
using ClipSprite.Core.History;
using Microsoft.Data.Sqlite;
using Xunit;

namespace ClipSprite.Storage.Tests;

public sealed class HistoryStoreTests : IDisposable
{
    private static readonly DateTimeOffset CapturedAt = new(2026, 11, 11, 10, 0, 0, TimeSpan.FromHours(8));

    private readonly string _directory;
    private readonly string _databasePath;

    public HistoryStoreTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), "clipsprites-storage-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
        _databasePath = Path.Combine(_directory, "history.db");
    }

    [Fact]
    public void OpensWithFts5AndTheTrigramTokenizer()
    {
        using var store = Open();
        var diagnostics = store.GetDiagnostics();

        Assert.True(diagnostics.Fts5Compiled);
        Assert.True(diagnostics.TrigramTokenizerAvailable);
        Assert.False(string.IsNullOrWhiteSpace(diagnostics.SqliteVersion));
    }

    [Fact]
    public void SqliteIsNewEnoughForTheTrigramTokenizer()
    {
        using var store = Open();
        var version = Version.Parse(store.GetDiagnostics().SqliteVersion);

        // The trigram tokenizer arrived in SQLite 3.34.0.
        Assert.True(version >= new Version(3, 34, 0), $"bundled SQLite is {version}.");
    }

    [Fact]
    public void JournalModeIsWal()
    {
        using var store = Open();

        Assert.Equal("wal", store.GetDiagnostics().JournalMode, ignoreCase: true);
    }

    [Fact]
    public void InsertReturnsTheNewRowId()
    {
        using var store = Open();

        var first = store.Insert(NewText("hello world", "hash-1"));
        var second = store.Insert(NewText("goodbye world", "hash-2"));

        Assert.True(first > 0);
        Assert.True(second > first);
    }

    [Fact]
    public void ReinsertingTheSameKindAndHashReturnsTheExistingId()
    {
        using var store = Open();

        var first = store.Insert(NewText("hello world", "hash-1"));
        var again = store.Insert(NewText("a different preview", "hash-1"));

        Assert.Equal(first, again);
        Assert.Equal(1, store.GetDiagnostics().ItemCount);
    }

    [Fact]
    public void TheSameHashUnderADifferentKindIsADifferentItem()
    {
        using var store = Open();

        var text = store.Insert(NewText("hello world", "shared-hash"));
        var image = store.Insert(new ClipItem(0, ClipItemKind.Image, "shared-hash", "image", 42, @"data\sprites\a.png", CapturedAt));

        Assert.NotEqual(text, image);
        Assert.Equal(2, store.GetDiagnostics().ItemCount);
    }

    [Fact]
    public void ThreeCharacterChineseSubstringIsFoundThroughTrigram()
    {
        using var store = Open();
        store.Insert(NewText("你好世界", "cn-1"));
        store.Insert(NewText("Hello World", "en-1"));

        var hits = store.Search("你好世");

        Assert.Single(hits);
        Assert.Equal("你好世界", hits[0].Preview);
        Assert.Equal(SearchStrategy.TrigramMatch, store.LastSearch!.Strategy);
    }

    [Fact]
    public void TwoCharacterChineseSubstringIsFoundAndTheStrategySaysHowShould()
    {
        using var store = Open();
        store.Insert(NewText("你好世界", "cn-1"));
        store.Insert(NewText("Hello World", "en-1"));

        var hits = store.Search("好世");

        Assert.Single(hits);
        Assert.Equal("你好世界", hits[0].Preview);
        Assert.DoesNotContain(hits, item => item.Preview.Contains("Hello", StringComparison.Ordinal));

        // Two characters cannot form a trigram, so this went through the LIKE
        // path. The point of the assertion is that the store says so instead of
        // letting the caller believe the index answered it.
        Assert.Equal(SearchStrategy.SubstringLike, store.LastSearch!.Strategy);
        Assert.Equal(2, store.LastSearch.ScalarCount);
    }

    [Fact]
    public void ThreeCharacterLatinSubstringIsFoundThroughTrigram()
    {
        using var store = Open();
        store.Insert(NewText("Hello World", "en-1"));
        store.Insert(NewText("你好世界", "cn-1"));

        var hits = store.Search("ell");

        Assert.Single(hits);
        Assert.Equal(SearchStrategy.TrigramMatch, store.LastSearch!.Strategy);
    }

    [Fact]
    public void SearchIsCaseInsensitiveForAscii()
    {
        using var store = Open();
        store.Insert(NewText("Hello World", "en-1"));

        var hits = store.Search("hello");

        Assert.Single(hits);
        Assert.Equal("Hello World", hits[0].Preview);
    }

    [Fact]
    public void SearchRecordsItsTimingAndResultCount()
    {
        using var store = Open();
        store.Insert(NewText("Hello World", "en-1"));

        store.Search("hello");

        var last = Assert.IsType<SearchDiagnostics>(store.LastSearch);
        Assert.Equal(1, last.ResultCount);
        Assert.True(last.ElapsedMicroseconds >= 0);
        Assert.False(string.IsNullOrWhiteSpace(last.Reason));
    }

    [Fact]
    public void EmptyQueryReturnsNothingAndSaysSo()
    {
        using var store = Open();
        store.Insert(NewText("Hello World", "en-1"));

        Assert.Empty(store.Search("   "));
        Assert.Equal(0, store.LastSearch!.ResultCount);
    }

    [Fact]
    public void SearchHonoursTheLimit()
    {
        using var store = Open();
        for (var i = 0; i < 10; i++)
        {
            store.Insert(NewText($"shared needle {i}", $"hash-{i}"));
        }

        Assert.Equal(3, store.Search("needle", 3).Count);
        Assert.Equal(10, store.Search("needle", 50).Count);
    }

    [Fact]
    public void DeleteRemovesTheItemAndItsIndexEntry()
    {
        using var store = Open();
        var id = store.Insert(NewText("deletable needle", "hash-1"));

        store.Delete(id);

        Assert.Empty(store.Search("deletable"));
        Assert.Equal(0, store.GetDiagnostics().ItemCount);
        Assert.Equal(0, store.GetDiagnostics().FtsRowCount);
    }

    [Fact]
    public void ClearEmptiesItemsAndTheIndexTogether()
    {
        using var store = Open();
        store.Insert(NewText("alpha needle", "hash-1"));
        store.Insert(NewText("beta needle", "hash-2"));

        store.Clear();

        var diagnostics = store.GetDiagnostics();
        Assert.Equal(0, diagnostics.ItemCount);
        Assert.Equal(0, diagnostics.FtsRowCount);
    }

    [Fact]
    public void UpdatingAPreviewKeepsTheIndexInSyncThroughTheTrigger()
    {
        using var store = Open();
        var id = store.Insert(NewText("original needle", "hash-1"));

        // Written around the store on purpose: the index has to follow the
        // table itself, not this class's bookkeeping.
        using (var connection = new SqliteConnection($"Data Source={_databasePath};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            // search_text mirrors content, so a bare preview update leaves the
            // body searchable by design; both indexed columns are set here.
            command.CommandText = "UPDATE items SET preview = 'replacement haystack', search_text = 'replacement haystack' WHERE id = $id;";
            command.Parameters.AddWithValue("$id", id);
            command.ExecuteNonQuery();
        }

        Assert.Empty(store.Search("original"));
        Assert.Single(store.Search("replacement"));
    }

    [Fact]
    public void IndexRowCountTracksItemRowCountAcrossOperations()
    {
        using var store = Open();

        for (var i = 0; i < 5; i++)
        {
            store.Insert(NewText($"item number {i}", $"hash-{i}"));
        }

        Assert.Equal(5, store.GetDiagnostics().ItemCount);
        Assert.Equal(5, store.GetDiagnostics().FtsRowCount);

        store.Delete(3);

        Assert.Equal(4, store.GetDiagnostics().ItemCount);
        Assert.Equal(4, store.GetDiagnostics().FtsRowCount);
    }

    [Fact]
    public void BlobPathAndTimestampRoundTrip()
    {
        using var store = Open();
        var stored = new ClipItem(0, ClipItemKind.Image, "img-hash", "a picture", 2048, @"data\sprites\custom\x.png", CapturedAt);

        var id = store.Insert(stored);
        var found = store.Search("picture");

        Assert.Single(found);
        Assert.Equal(id, found[0].Id);
        Assert.Equal(@"data\sprites\custom\x.png", found[0].BlobPath);
        Assert.Equal(CapturedAt.ToUnixTimeMilliseconds(), found[0].CreatedAt.ToUnixTimeMilliseconds());

        store.Insert(NewText("no blob here", "text-hash"));
        var text = store.Search("no blob");
        Assert.Null(text[0].BlobPath);
    }

    [Fact]
    public void SixHundredScalarsOfEmojiSurvivePreviewAndStorage()
    {
        var builder = new StringBuilder();
        for (var i = 0; i < 300; i++)
        {
            builder.Append("😄");
        }

        for (var i = 0; i < 50; i++)
        {
            builder.Append("👨‍👩‍👧‍👦");
        }

        var source = builder.ToString();
        Assert.True(CountScalars(source) > 600, "the fixture must exceed the preview limit.");

        var preview = TextPreview.Truncate(source);

        Assert.True(CountScalars(preview) <= TextPreview.DefaultMaxScalars, $"{CountScalars(preview)} scalars.");
        Assert.DoesNotContain('�', preview);
        Assert.NotEmpty(preview);

        using var store = Open();
        var id = store.Insert(NewText(preview, "emoji-hash"));

        Assert.True(id > 0);
        var diagnostics = store.GetDiagnostics();
        Assert.Equal(1, diagnostics.ItemCount);
        Assert.Equal(1, diagnostics.FtsRowCount);
    }

    [Fact]
    public void ReopeningTheSameFileKeepsTheItems()
    {
        long id;
        using (var store = Open())
        {
            id = store.Insert(NewText("persistent needle", "hash-1"));
        }

        using var reopened = Open();

        Assert.Equal(id, reopened.Search("persistent")[0].Id);
        Assert.Equal(1, reopened.GetDiagnostics().ItemCount);
    }

    [Fact]
    public void NumericLookingQueriesAreTreatedAsTextNotSyntax()
    {
        using var store = Open();
        store.Insert(NewText("code 12345 and 67", "hash-1"));

        // A bare MATCH of these would be an FTS5 syntax error near the quote or
        // a boolean operator; the store quotes the phrase.
        Assert.Single(store.Search("12345"));
        Assert.Single(store.Search("and"));
    }

    [Fact]
    public void LongText_StoresFullContentAnd500ScalarPreview()
    {
        using var store = Open();
        var content = string.Concat(Enumerable.Repeat("字", 1200));
        var hash = ClipboardFingerprint.Compute(ClipboardPayloadKind.Text, Encoding.UTF8.GetBytes(content));

        store.Insert(NewText(
            TextPreview.Truncate(content),
            hash,
            content,
            Encoding.UTF8.GetByteCount(content)));

        var item = store.GetRecent(1)[0];

        Assert.Equal(content, item.Content);
        Assert.Equal(1200, CountScalars(item.Content!));
        Assert.Equal(TextPreview.DefaultMaxScalars, CountScalars(item.Preview));
        Assert.Equal(Encoding.UTF8.GetByteCount(content), item.ByteSize);
    }

    [Fact]
    public void DuplicateCopy_UpdatesTimestampAndMovesToFront()
    {
        using var store = Open();
        var first = store.Upsert(new ClipItem(
            0, ClipItemKind.Text, "hash-1", "first", 5, null, CapturedAt, "first"));
        var second = store.Upsert(new ClipItem(
            0, ClipItemKind.Text, "hash-2", "second", 6, null, CapturedAt.AddMinutes(1), "second"));
        var again = store.Upsert(new ClipItem(
            0, ClipItemKind.Text, "hash-1", "first again", 31, null, CapturedAt.AddMinutes(2), "first again"));

        Assert.True(first.Created);
        Assert.True(second.Created);
        Assert.False(again.Created);
        Assert.Equal(first.Id, again.Id);
        Assert.Equal(2, store.GetDiagnostics().ItemCount);

        var recent = store.GetRecent(10);
        Assert.Equal([again.Id, second.Id], recent.Select(item => item.Id));
        Assert.Equal("first again", recent[0].Preview);
        Assert.True(recent[0].CreatedAt > recent[1].CreatedAt);
    }

    [Fact]
    public void GetRecent_ReturnsNewestFirstAndHonoursLimit()
    {
        using var store = Open();
        var ids = new List<long>();
        for (var i = 0; i < 5; i++)
        {
            ids.Add(store.Insert(new ClipItem(
                0, ClipItemKind.Text, "hash-" + i, "preview-" + i, i, null, CapturedAt.AddMinutes(i))));
        }

        var recent = store.GetRecent(3);

        Assert.Equal([ids[4], ids[3], ids[2]], recent.Select(item => item.Id));
    }

    [Fact]
    public void TrimTo_KeepsOnlyNewestTenAndFtsCountMatches()
    {
        using var store = Open();
        var ids = new List<long>();
        for (var i = 0; i < 12; i++)
        {
            ids.Add(store.Insert(new ClipItem(
                0, ClipItemKind.Text, "hash-" + i, "needle-" + i, i, null, CapturedAt.AddMinutes(i))));
        }

        var deleted = store.TrimTo(10);

        Assert.Equal(2, deleted);
        var diagnostics = store.GetDiagnostics();
        Assert.Equal(10, diagnostics.ItemCount);
        Assert.Equal(10, diagnostics.FtsRowCount);
        Assert.Equal(ids.Skip(2).Reverse(), store.GetRecent(10).Select(item => item.Id));
        Assert.Empty(store.Search("needle-0"));
        Assert.Single(store.Search("needle-11"));
    }

    [Fact]
    public void OldSchema_WithoutContent_GetsColumnAndKeepsRows()
    {
        var capturedMs = CapturedAt.ToUnixTimeMilliseconds();
        using (var connection = new SqliteConnection($"Data Source={_databasePath};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE items (
                    id           INTEGER PRIMARY KEY,
                    kind         INTEGER NOT NULL,
                    content_hash TEXT    NOT NULL,
                    preview      TEXT    NOT NULL,
                    byte_size    INTEGER NOT NULL,
                    blob_path    TEXT    NULL,
                    created_at   INTEGER NOT NULL,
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
                INSERT INTO items (kind, content_hash, preview, byte_size, blob_path, created_at)
                VALUES (0, 'old-hash', 'old preview', 11, NULL, $created);
                """;
            command.Parameters.AddWithValue("$created", capturedMs);
            command.ExecuteNonQuery();
        }

        using var store = Open();

        var item = store.GetRecent(10).Single();
        Assert.Equal("old-hash", item.ContentHash);
        Assert.Equal("old preview", item.Preview);
        Assert.Null(item.Content);
        Assert.Single(store.Search("old"));

        using var check = new SqliteConnection($"Data Source={_databasePath};Pooling=False");
        check.Open();
        using var version = check.CreateCommand();
        version.CommandText = "PRAGMA user_version;";
        Assert.Equal(3L, Convert.ToInt64(version.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture));

        using var columns = check.CreateCommand();
        columns.CommandText = "PRAGMA table_info(items);";
        using var reader = columns.ExecuteReader();
        var names = new List<string>();
        while (reader.Read())
        {
            names.Add(reader.GetString(1));
        }

        Assert.Contains("content", names);
        Assert.Contains("search_text", names);
    }

    [Fact]
    public void TextHash_IsStableAcrossUtf8Encoding()
    {
        const string text = "你好，ClipSprite 🙂";
        var bytes = Encoding.UTF8.GetBytes(text);
        var noBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(text);

        var first = ClipboardFingerprint.Compute(ClipboardPayloadKind.Text, bytes);
        var second = ClipboardFingerprint.Compute(ClipboardPayloadKind.Text, noBom);

        Assert.Equal(first, second);
        Assert.Equal("text:" + Convert.ToHexStringLower(
            System.Security.Cryptography.SHA256.HashData(bytes)), first);
        Assert.NotEqual(first, ClipboardFingerprint.Compute(ClipboardPayloadKind.Text, Encoding.Unicode.GetBytes(text)));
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

    private static ClipItem NewText(string preview, string hash, string? content = null, long? byteSize = null) =>
        new(0, ClipItemKind.Text, hash, preview, byteSize ?? preview.Length, null, CapturedAt, content);

    private static int CountScalars(string value)
    {
        var count = 0;
        foreach (var _ in value.EnumerateRunes())
        {
            count++;
        }

        return count;
    }
}
