using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using ClipSprite.Core.History;
using Microsoft.Data.Sqlite;

namespace ClipSprite.Storage;

/// <summary>The clipboard history index.</summary>
/// <remarks>
/// <para>
/// One table plus an FTS5 index over the preview column. The index is
/// <b>external content</b> (<c>content='items'</c>): the text lives once, in
/// <c>items</c>, and <c>items_fts</c> only stores the inverted index. Keeping a
/// second full copy of every preview would double the file size for no gain.
/// </para>
/// <para>
/// Because the index is external, it is kept in step by triggers, not by the
/// store's own code. That matters: anything that writes to <c>items</c> - a
/// future migration, a repair script, a developer with a SQL console - stays
/// consistent without going through this class.
/// </para>
/// <para>
/// The tokenizer is <c>trigram</c>, which gives substring search: "好世" is
/// found inside "你好世界" and "ell" inside "Hello". The default tokenizer
/// would only match whole words and would make Chinese search useless, since
/// Chinese text has no spaces to split on.
/// </para>
/// </remarks>
public sealed class HistoryStore : IDisposable
{
    /// <summary>Characters a query needs before the trigram index can serve it.</summary>
    public const int MinimumTrigramScalars = 3;

    /// <summary>Characters of body text the search column keeps (§5.9).</summary>
    public const int MaxSearchTextScalars = 8_192;

    /// <summary>The schema version this build writes.</summary>
    public const int SchemaVersion = 3;

    /// <summary>Reason recorded when the quota cannot be met without dropping the item just captured.</summary>
    public const string QuotaOverflowSingleItem = "quota-overflow-single-item";

    private const string SchemaSql = """
        CREATE TABLE IF NOT EXISTS items (
            id           INTEGER PRIMARY KEY,
            kind         INTEGER NOT NULL,
            content_hash TEXT    NOT NULL,
            preview      TEXT    NOT NULL,
            byte_size    INTEGER NOT NULL,
            blob_path    TEXT    NULL,
            created_at   INTEGER NOT NULL,
            content      TEXT    NULL,
            search_text  TEXT    NOT NULL DEFAULT '',
            UNIQUE (kind, content_hash)
        );

        CREATE INDEX IF NOT EXISTS items_created_at ON items (created_at, id);

        CREATE VIRTUAL TABLE IF NOT EXISTS items_fts USING fts5(
            preview,
            search_text,
            content       = 'items',
            content_rowid = 'id',
            tokenize      = 'trigram'
        );

        CREATE TRIGGER IF NOT EXISTS items_ai AFTER INSERT ON items BEGIN
            INSERT INTO items_fts (rowid, preview, search_text)
            VALUES (new.id, new.preview, new.search_text);
        END;

        CREATE TRIGGER IF NOT EXISTS items_ad AFTER DELETE ON items BEGIN
            INSERT INTO items_fts (items_fts, rowid, preview, search_text)
            VALUES ('delete', old.id, old.preview, old.search_text);
        END;

        CREATE TRIGGER IF NOT EXISTS items_au AFTER UPDATE ON items BEGIN
            INSERT INTO items_fts (items_fts, rowid, preview, search_text)
            VALUES ('delete', old.id, old.preview, old.search_text);
            INSERT INTO items_fts (rowid, preview, search_text)
            VALUES (new.id, new.preview, new.search_text);
        END;
        """;

    private readonly SqliteConnection _connection;
    private readonly StorageOptions _options;
    private bool _disposed;

    /// <summary>Opens (creating if needed) the history database at <paramref name="databasePath"/>.</summary>
    /// <exception cref="StorageNotSupportedException">
    /// The SQLite build has no FTS5, or FTS5 has no trigram tokenizer. Opening
    /// fails rather than degrading to a tokenizer that cannot do substrings.
    /// </exception>
    public HistoryStore(string databasePath, StorageOptions options)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        ArgumentNullException.ThrowIfNull(options);

        _options = options.Validate();
        DatabasePath = Path.GetFullPath(databasePath);

        var directory = Path.GetDirectoryName(DatabasePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = DatabasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
        };

        _connection = new SqliteConnection(builder.ToString());
        _connection.Open();

        try
        {
            ApplyPragmas();
            CreateSchema();
        }
        catch
        {
            _connection.Dispose();
            throw;
        }
    }

    /// <summary>Absolute path of the database file.</summary>
    public string DatabasePath { get; }

    /// <summary>Stores <paramref name="item"/> and returns its id.</summary>
    /// <remarks>
    /// Re-inserting the same (kind, content hash) updates the existing row and
    /// moves it to the front, instead of creating a duplicate: the same thing
    /// copied twice is one history entry, and "copied again" means "used again
    /// now". <see cref="Upsert"/> reports which case happened.
    /// </remarks>
    public long Insert(ClipItem item) => Upsert(item).Id;

    /// <summary>
    /// Inserts a new row or refreshes the existing one and reports whether the
    /// (kind, content hash) pair was already present.
    /// </summary>
    public HistoryWriteResult Upsert(ClipItem item)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(item);

        var existed = FindId(item.Kind, item.ContentHash) is not null;

        using var command = _connection.CreateCommand();
        command.CommandText = """
            INSERT INTO items (kind, content_hash, preview, byte_size, blob_path, created_at, content, search_text)
            VALUES ($kind, $hash, $preview, $size, $blob, $created, $content, $search)
            ON CONFLICT (kind, content_hash) DO UPDATE SET
              preview = excluded.preview,
              byte_size = excluded.byte_size,
              blob_path = excluded.blob_path,
              content = excluded.content,
              created_at = excluded.created_at,
              search_text = excluded.search_text
            RETURNING id;
            """;
        command.Parameters.AddWithValue("$kind", (int)item.Kind);
        command.Parameters.AddWithValue("$hash", item.ContentHash);
        command.Parameters.AddWithValue("$preview", item.Preview);
        command.Parameters.AddWithValue("$size", item.ByteSize);
        command.Parameters.AddWithValue("$blob", (object?)item.BlobPath ?? DBNull.Value);
        command.Parameters.AddWithValue("$created", item.CreatedAt.ToUnixTimeMilliseconds());
        command.Parameters.AddWithValue("$content", (object?)item.Content ?? DBNull.Value);
        command.Parameters.AddWithValue("$search", BuildSearchText(item.Content, item.Preview));

        return command.ExecuteScalar() is long id
            ? new HistoryWriteResult(id, Created: !existed)
            : throw new InvalidOperationException(
                "The insert returned no id; the row could not be read back.");
    }

    /// <summary>Returns the newest <paramref name="limit"/> entries, newest first.</summary>
    public IReadOnlyList<ClipItem> GetRecent(int limit)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        using var command = _connection.CreateCommand();
        command.CommandText = """
            SELECT id, kind, content_hash, preview, byte_size, blob_path, created_at, content
            FROM items
            ORDER BY created_at DESC, id DESC
            LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$limit", limit);

        return ReadItems(command);
    }

    /// <summary>Reads one row by id, or null when it has been trimmed away.</summary>
    /// <remarks>
    /// The popup copies by id rather than by the text it already shows: an
    /// image row has no text to copy, and a file list must be restored from its
    /// stored paths, not from its preview.
    /// </remarks>
    public ClipItem? GetById(long id)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using var command = _connection.CreateCommand();
        command.CommandText = """
            SELECT id, kind, content_hash, preview, byte_size, blob_path, created_at, content
            FROM items
            WHERE id = $id
            LIMIT 1;
            """;
        command.Parameters.AddWithValue("$id", id);

        var items = ReadItems(command);
        return items.Count > 0 ? items[0] : null;
    }

    /// <summary>
    /// Keeps only the newest <paramref name="maxItems"/> entries and returns how
    /// many rows were deleted. Deletes go through the table's delete trigger, so
    /// the FTS index stays consistent.
    /// </summary>
    public int TrimTo(int maxItems)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxItems);

        using var command = _connection.CreateCommand();
        command.CommandText = """
            DELETE FROM items
            WHERE id NOT IN (
                SELECT id FROM items ORDER BY created_at DESC, id DESC LIMIT $max
            );
            """;
        command.Parameters.AddWithValue("$max", maxItems);

        return command.ExecuteNonQuery();
    }

    /// <summary>Sum of every stored payload's <c>byte_size</c>, the number the disk quota compares (§5.10).</summary>
    public long GetTotalByteSize()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return ScalarLong("SELECT COALESCE(SUM(byte_size), 0) FROM items;");
    }

    /// <summary>Oldest entries first, which is the order a quota evicts in.</summary>
    public IReadOnlyList<ClipItem> GetOldest(int limit)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        using var command = _connection.CreateCommand();
        command.CommandText = """
            SELECT id, kind, content_hash, preview, byte_size, blob_path, created_at, content
            FROM items
            ORDER BY created_at ASC, id ASC
            LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$limit", limit);

        return ReadItems(command);
    }

    /// <summary>
    /// Deletes the oldest entries until the stored bytes fit
    /// <paramref name="maxTotalBytes"/>, and returns how many rows went.
    /// </summary>
    /// <param name="keepItemId">
    /// The row that must survive. It is the item just captured: dropping it
    /// would mean the popup shows a notification for something that was
    /// immediately thrown away.
    /// </param>
    /// <remarks>
    /// When the kept row alone is larger than the quota, nothing can satisfy
    /// the limit; the row stays and <see cref="LastQuotaReason"/> records
    /// <c>quota-overflow-single-item</c> rather than deleting everything else
    /// and the item too. Deletes are ordinary DELETE statements, so the FTS
    /// triggers fire and the index stays in step.
    /// </remarks>
    public int EnforceQuota(long maxTotalBytes, long keepItemId)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentOutOfRangeException.ThrowIfNegative(maxTotalBytes);

        LastQuotaReason = null;

        var total = GetTotalByteSize();
        if (total <= maxTotalBytes)
        {
            return 0;
        }

        var deleted = 0;
        foreach (var item in GetOldest(int.MaxValue))
        {
            if (total <= maxTotalBytes)
            {
                break;
            }

            if (item.Id == keepItemId)
            {
                continue;
            }

            Delete(item.Id);
            total -= item.ByteSize;
            deleted++;
        }

        if (total > maxTotalBytes)
        {
            LastQuotaReason = QuotaOverflowSingleItem;
        }

        return deleted;
    }

    /// <summary>Every blob path still referenced by a row; feeds orphan cleanup.</summary>
    public IReadOnlySet<string> GetReferencedBlobPaths()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var command = _connection.CreateCommand();
        command.CommandText = "SELECT DISTINCT blob_path FROM items WHERE blob_path IS NOT NULL;";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            paths.Add(reader.GetString(0));
        }

        return paths;
    }

    /// <summary>
    /// Why the last <see cref="EnforceQuota"/> could not reach the limit, or
    /// null when it did (or was not needed).
    /// </summary>
    public string? LastQuotaReason { get; private set; }

    /// <summary>Finds history entries whose preview contains <paramref name="query"/>.</summary>
    public IReadOnlyList<ClipItem> Search(string query, int limit = 50)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        if (string.IsNullOrWhiteSpace(query))
        {
            LastSearch = new SearchDiagnostics(query ?? string.Empty, SearchStrategy.TrigramMatch, 0, 0, 0, "empty query");
            return [];
        }

        var scalars = CountScalars(query);
        var strategy = scalars >= MinimumTrigramScalars
            ? SearchStrategy.TrigramMatch
            : SearchStrategy.SubstringLike;

        var reason = strategy == SearchStrategy.TrigramMatch
            ? $"{scalars} characters form at least one complete trigram"
            : $"{scalars} characters cannot form a trigram (needs {MinimumTrigramScalars}); " +
              "answered by a LIKE scan over items.preview, recorded here rather than hidden";

        var stopwatch = Stopwatch.StartNew();
        var results = strategy == SearchStrategy.TrigramMatch
            ? RunMatch(query, limit)
            : RunLike(query, limit);
        stopwatch.Stop();

        LastSearch = new SearchDiagnostics(
            query,
            strategy,
            scalars,
            results.Count,
            stopwatch.Elapsed.Ticks / 10,
            reason);

        return results;
    }

    /// <summary>Removes one history entry.</summary>
    public void Delete(long id)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using var command = _connection.CreateCommand();
        command.CommandText = "DELETE FROM items WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id);
        command.ExecuteNonQuery();
    }

    /// <summary>Removes every history entry.</summary>
    public void Clear()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using var command = _connection.CreateCommand();
        command.CommandText = "DELETE FROM items;";
        command.ExecuteNonQuery();
    }

    /// <summary>Rebuilds the search index from <c>items</c>.</summary>
    /// <remarks>
    /// Exists as an explicit repair, not as something the store does on open: a
    /// silent rebuild would paper over a broken trigger exactly when the broken
    /// trigger is the thing worth knowing about.
    /// </remarks>
    public void RebuildSearchIndex()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using var command = _connection.CreateCommand();
        command.CommandText = "INSERT INTO items_fts (items_fts) VALUES ('rebuild');";
        command.ExecuteNonQuery();
    }

    /// <summary>Reports the engine and the store's current shape.</summary>
    public StorageDiagnostics GetDiagnostics()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        return new StorageDiagnostics(
            SqliteVersion: ScalarString("SELECT sqlite_version();"),
            Fts5Compiled: ScalarLong("SELECT count(*) FROM pragma_compile_options WHERE compile_options = 'ENABLE_FTS5';") > 0,
            TrigramTokenizerAvailable: true,
            JournalMode: ScalarString("PRAGMA journal_mode;"),
            ItemCount: ScalarLong("SELECT count(*) FROM items;"),
            FtsRowCount: ScalarLong("SELECT count(*) FROM items_fts;"),
            DatabaseBytes: FileByteLength(DatabasePath),
            WalBytes: FileByteLength(DatabasePath + "-wal"),
            DatabasePath: DatabasePath,
            LastSearch: LastSearch);
    }

    /// <summary>What the most recent <see cref="Search"/> did, for callers that must not guess.</summary>
    public SearchDiagnostics? LastSearch { get; private set; }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        try
        {
            // A WAL left behind means the next reader has to replay it; folding
            // it back in on the way out keeps the database a single file at rest.
            using var checkpoint = _connection.CreateCommand();
            checkpoint.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
            checkpoint.ExecuteNonQuery();
        }
        catch (SqliteException)
        {
            // Closing is more important than a tidy checkpoint; the log will be
            // replayed on the next open.
        }

        _connection.Dispose();
    }

    private void ApplyPragmas()
    {
        Execute("PRAGMA busy_timeout = " + _options.BusyTimeoutMilliseconds.ToString(CultureInfo.InvariantCulture) + ";");
        Execute("PRAGMA foreign_keys = ON;");
        Execute("PRAGMA synchronous = NORMAL;");

        if (_options.UseWriteAheadLog)
        {
            // journal_mode returns a row and cannot run inside a transaction.
            var mode = ScalarString("PRAGMA journal_mode = WAL;");
            if (!string.Equals(mode, "wal", StringComparison.OrdinalIgnoreCase))
            {
                throw new StorageNotSupportedException(
                    $"Expected journal_mode 'wal' after the pragma but the engine reported '{mode}'. " +
                    "History reads would block captures, so this is treated as unsupported rather than accepted.");
            }
        }
    }

    private void CreateSchema()
    {
        try
        {
            var version = ScalarLong("PRAGMA user_version;");

            if (version >= SchemaVersion)
            {
                // Current database: the IF NOT EXISTS statements only repair a
                // missing index or trigger, which is cheap and never destructive.
                Execute(SchemaSql);
                return;
            }

            if (!TableExists("items"))
            {
                // A brand new database: the v3 schema is created whole.
                Execute(SchemaSql);
                Execute("PRAGMA user_version = " + SchemaVersion.ToString(CultureInfo.InvariantCulture) + ";");
                return;
            }

            MigrateToCurrent(version);
        }
        catch (SqliteException ex)
        {
            throw new StorageNotSupportedException(
                "Could not create the history schema. The usual cause is an SQLite build without FTS5, " +
                "or without the FTS5 'trigram' tokenizer, which this product requires for substring and " +
                "Chinese search. Refusing to open rather than quietly using a tokenizer that cannot do it.",
                ex);
        }
    }

    /// <summary>
    /// Brings a v1 or v2 database to v3 in one transaction (task book §5.9).
    /// </summary>
    /// <remarks>
    /// The index has to be dropped before the table gains a column, because an
    /// external-content FTS table reads its columns by position; rebuilding it
    /// afterwards is the only way to index the new column. Any failure rolls the
    /// whole thing back and refuses to open, so a half-migrated database is
    /// never left behind for a later open to misinterpret.
    /// </remarks>
    private void MigrateToCurrent(long version)
    {
        using var transaction = _connection.BeginTransaction();
        try
        {
            using var command = _connection.CreateCommand();
            command.Transaction = transaction;

            ExecuteIn(command, "DROP TRIGGER IF EXISTS items_ai;");
            ExecuteIn(command, "DROP TRIGGER IF EXISTS items_ad;");
            ExecuteIn(command, "DROP TRIGGER IF EXISTS items_au;");
            ExecuteIn(command, "DROP TABLE IF EXISTS items_fts;");

            // v1 had no content column; its preview is all that ever existed.
            EnsureColumn(command, "content", "ALTER TABLE items ADD COLUMN content TEXT NULL;");
            EnsureColumn(command, "search_text", "ALTER TABLE items ADD COLUMN search_text TEXT NOT NULL DEFAULT '';");

            BackfillSearchText(command);

            ExecuteIn(command, SchemaSql);
            ExecuteIn(command, "INSERT INTO items_fts (items_fts) VALUES ('rebuild');");
            ExecuteIn(command, "PRAGMA user_version = " + SchemaVersion.ToString(CultureInfo.InvariantCulture) + ";");

            transaction.Commit();
        }
        catch
        {
            transaction.Rollback();
            throw;
        }
    }

    private void BackfillSearchText(SqliteCommand command)
    {
        var rows = new List<(long Id, string? Content, string Preview)>();
        command.CommandText = "SELECT id, content, preview FROM items;";
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                rows.Add((
                    reader.GetInt64(0),
                    reader.IsDBNull(1) ? null : reader.GetString(1),
                    reader.GetString(2)));
            }
        }

        command.CommandText = "UPDATE items SET search_text = $text WHERE id = $id;";
        var textParameter = command.Parameters.Add("$text", SqliteType.Text);
        var idParameter = command.Parameters.Add("$id", SqliteType.Integer);
        foreach (var row in rows)
        {
            textParameter.Value = BuildSearchText(row.Content, row.Preview);
            idParameter.Value = row.Id;
            command.ExecuteNonQuery();
        }

        command.Parameters.Clear();
    }

    /// <summary>
    /// The text the index searches: the full body when there is one, otherwise
    /// the preview, cut to <see cref="MaxSearchTextScalars"/> with control
    /// characters flattened to spaces.
    /// </summary>
    /// <remarks>
    /// A single 2 MB text would otherwise make every trigram of it an index
    /// entry; 8192 characters is far past what a person scrolls to in a search
    /// box, and it is what the task book fixes as the cap.
    /// </remarks>
    internal static string BuildSearchText(string? content, string preview)
    {
        var source = string.IsNullOrWhiteSpace(content) ? preview ?? string.Empty : content;
        var builder = new System.Text.StringBuilder(Math.Min(source.Length, MaxSearchTextScalars));
        var count = 0;

        foreach (var rune in source.EnumerateRunes())
        {
            if (count == MaxSearchTextScalars)
            {
                break;
            }

            count++;

            // Newlines and tabs are control characters; a non-breaking space is
            // not, but it would still split a word for the tokenizer.
            var isControl = Rune.GetUnicodeCategory(rune) == UnicodeCategory.Control;
            builder.Append(isControl || rune.Value == '\u00A0' ? ' ' : rune.ToString());
        }

        return builder.ToString();
    }

    private bool TableExists(string name)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = "SELECT count(*) FROM sqlite_master WHERE type = 'table' AND name = $name;";
        command.Parameters.AddWithValue("$name", name);
        return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture) > 0;
    }

    private void EnsureColumn(SqliteCommand command, string column, string alterSql)
    {
        var exists = false;
        command.CommandText = "PRAGMA table_info(items);";
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                if (string.Equals(reader.GetString(1), column, StringComparison.OrdinalIgnoreCase))
                {
                    exists = true;
                    break;
                }
            }
        }

        if (!exists)
        {
            ExecuteIn(command, alterSql);
        }
    }

    private static void ExecuteIn(SqliteCommand command, string sql)
    {
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private IReadOnlyList<ClipItem> RunMatch(string query, int limit)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = """
            SELECT i.id, i.kind, i.content_hash, i.preview, i.byte_size, i.blob_path, i.created_at, i.content
            FROM items_fts
            JOIN items i ON i.id = items_fts.rowid
            WHERE items_fts MATCH $q
            ORDER BY i.created_at DESC, i.id DESC
            LIMIT $limit;
            """;

        // A quoted FTS5 string treats % and _ as ordinary characters and keeps
        // the whole query as one phrase, which is what "substring" means here.
        command.Parameters.AddWithValue("$q", "\"" + query.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"");
        command.Parameters.AddWithValue("$limit", limit);

        return ReadItems(command);
    }

    private IReadOnlyList<ClipItem> RunLike(string query, int limit)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = """
            SELECT i.id, i.kind, i.content_hash, i.preview, i.byte_size, i.blob_path, i.created_at, i.content
            FROM items i
            WHERE i.preview LIKE '%' || $q || '%' ESCAPE '\'
               OR i.search_text LIKE '%' || $q || '%' ESCAPE '\'
            ORDER BY i.created_at DESC, i.id DESC
            LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$q", EscapeLike(query));
        command.Parameters.AddWithValue("$limit", limit);

        return ReadItems(command);
    }

    private static List<ClipItem> ReadItems(SqliteCommand command)
    {
        var items = new List<ClipItem>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            items.Add(new ClipItem(
                reader.GetInt64(0),
                (ClipItemKind)reader.GetInt32(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetInt64(4),
                reader.IsDBNull(5) ? null : reader.GetString(5),
                DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(6)),
                reader.IsDBNull(7) ? null : reader.GetString(7)));
        }

        return items;
    }

    private long? FindId(ClipItemKind kind, string contentHash)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = "SELECT id FROM items WHERE kind = $kind AND content_hash = $hash;";
        command.Parameters.AddWithValue("$kind", (int)kind);
        command.Parameters.AddWithValue("$hash", contentHash);

        return command.ExecuteScalar() is long id ? id : null;
    }

    private void Execute(string sql)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private string ScalarString(string sql)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToString(command.ExecuteScalar(), CultureInfo.InvariantCulture) ?? string.Empty;
    }

    private long ScalarLong(string sql)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private static long FileByteLength(string path)
    {
        var info = new FileInfo(path);
        return info.Exists ? info.Length : 0;
    }

    private static int CountScalars(string value)
    {
        var count = 0;
        foreach (var _ in value.EnumerateRunes())
        {
            count++;
        }

        return count;
    }

    private static string EscapeLike(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
             .Replace("%", "\\%", StringComparison.Ordinal)
             .Replace("_", "\\_", StringComparison.Ordinal);
}
