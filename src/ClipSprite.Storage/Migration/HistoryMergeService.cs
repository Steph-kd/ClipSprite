using Microsoft.Data.Sqlite;

namespace ClipSprite.Storage.Migration;

/// <summary>The read-only merge plan for one source → target pair (task M2-4F S9).</summary>
public sealed record HistoryMergePlan(
    int SourceCount,
    int TargetCount,
    int NewCount,
    int DuplicateCount,
    int ExpectedFinalCount,
    bool AlreadyMerged,
    IReadOnlyList<string> BlobsToCopy);

/// <summary>The outcome of a merge.</summary>
public sealed record HistoryMergeResult(
    int Inserted,
    int Duplicates,
    int Trimmed,
    IReadOnlyList<long> TrimmedIds,
    int BlobsCopied,
    bool NoOp);

/// <summary>
/// Merges one ClipSprite history database into another (task M2-4F S9).
/// Deduplicates by <c>(kind, content_hash)</c>, preserves <c>created_at</c>,
/// copies referenced blob files by hash, applies the target retention and is
/// idempotent (a second run is a no-op). All writes happen in one transaction,
/// so a failure rolls the target back to its pre-merge state.
/// </summary>
public static class HistoryMergeService
{
    /// <summary>Computes the plan without writing anything.</summary>
    public static HistoryMergePlan Plan(string sourceDbPath, string targetDbPath, int retentionCount)
    {
        using var source = Open(sourceDbPath, readOnly: true);
        using var target = Open(targetDbPath, readOnly: true);

        var sourceRows = ReadRows(source);
        var targetKeys = new HashSet<string>(ReadKeys(target), StringComparer.Ordinal);

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var newRows = new List<Row>();
        var duplicates = 0;
        foreach (var row in sourceRows)
        {
            var key = Key(row);
            if (!seen.Add(key))
            {
                duplicates++;
                continue;
            }

            if (targetKeys.Contains(key))
            {
                duplicates++;
                continue;
            }

            newRows.Add(row);
        }

        var targetCount = targetKeys.Count;
        var expected = Math.Min(retentionCount > 0 ? retentionCount : int.MaxValue, targetCount + newRows.Count);
        var blobs = newRows
            .Where(r => !string.IsNullOrEmpty(r.BlobPath))
            .Select(r => r.BlobPath!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new HistoryMergePlan(
            sourceRows.Count,
            targetCount,
            newRows.Count,
            duplicates,
            expected,
            newRows.Count == 0,
            blobs);
    }

    /// <summary>
    /// Performs the merge. <paramref name="sourceDataRoot"/> and
    /// <paramref name="targetDataRoot"/> are the folders <c>blob_path</c> is
    /// relative to. Missing blob files abort (and roll back) the merge.
    /// </summary>
    public static HistoryMergeResult Merge(
        string sourceDbPath,
        string targetDbPath,
        string sourceDataRoot,
        string targetDataRoot,
        int retentionCount,
        Action<string>? log = null)
    {
        using var source = Open(sourceDbPath, readOnly: true);
        using var target = Open(targetDbPath, readOnly: false);

        var sourceRows = ReadRows(source);
        var targetKeys = new HashSet<string>(ReadKeys(target), StringComparer.Ordinal);

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var toInsert = new List<Row>();
        var duplicates = 0;
        foreach (var row in sourceRows)
        {
            var key = Key(row);
            if (!seen.Add(key) || targetKeys.Contains(key))
            {
                duplicates++;
                continue;
            }

            toInsert.Add(row);
        }

        if (toInsert.Count == 0)
        {
            log?.Invoke("merge: no-op (nothing new)");
            return new HistoryMergeResult(0, duplicates, 0, [], 0, NoOp: true);
        }

        var blobsCopied = 0;
        var inserted = 0;
        var trimmedIds = new List<long>();

        using (var transaction = target.BeginTransaction())
        {
            foreach (var row in toInsert)
            {
                if (!string.IsNullOrEmpty(row.BlobPath))
                {
                    CopyBlob(sourceDataRoot, targetDataRoot, row.BlobPath!);
                    blobsCopied++;
                }

                using var insert = target.CreateCommand();
                insert.Transaction = transaction;
                insert.CommandText = """
                    INSERT INTO items (kind, content_hash, preview, byte_size, blob_path, created_at, content, search_text)
                    VALUES ($kind, $hash, $preview, $size, $blob, $created, $content, $search);
                    """;
                insert.Parameters.AddWithValue("$kind", row.Kind);
                insert.Parameters.AddWithValue("$hash", row.Hash);
                insert.Parameters.AddWithValue("$preview", row.Preview);
                insert.Parameters.AddWithValue("$size", row.ByteSize);
                insert.Parameters.AddWithValue("$blob", (object?)row.BlobPath ?? DBNull.Value);
                insert.Parameters.AddWithValue("$created", row.CreatedAt);
                insert.Parameters.AddWithValue("$content", (object?)row.Content ?? DBNull.Value);
                insert.Parameters.AddWithValue("$search", row.SearchText);
                insert.ExecuteNonQuery();
                inserted++;
            }

            if (retentionCount > 0)
            {
                var sourceKeys = new HashSet<string>(toInsert.Select(Key), StringComparer.Ordinal);
                trimmedIds = Trim(target, transaction, retentionCount, sourceKeys);
            }

            transaction.Commit();
        }

        log?.Invoke($"merge: inserted={inserted} duplicates={duplicates} trimmed={trimmedIds.Count} blobs={blobsCopied}");
        return new HistoryMergeResult(inserted, duplicates, trimmedIds.Count, trimmedIds, blobsCopied, NoOp: false);
    }

    /// <summary>
    /// Tries to move each source item into the archive folder; anything Windows
    /// refuses to move (still open) is reported, never force-deleted.
    /// </summary>
    public static IReadOnlyList<string> ArchiveOccupiedReport(
        IEnumerable<string> sourcePaths,
        string archiveDirectory,
        Action<string, string> move)
    {
        Directory.CreateDirectory(archiveDirectory);
        var report = new List<string>();
        foreach (var path in sourcePaths)
        {
            var destination = Path.Combine(archiveDirectory, Path.GetFileName(path));
            try
            {
                move(path, destination);
            }
            catch (IOException)
            {
                report.Add("因被占用未归档：" + path);
            }
            catch (UnauthorizedAccessException)
            {
                report.Add("因被占用未归档：" + path);
            }
        }

        return report;
    }

    /// <summary>
    /// Trims to <paramref name="retentionCount"/> while protecting the merged
    /// source keys: old target-only rows are deleted first, so re-running the
    /// merge is a true no-op (every source key stays present).
    /// </summary>
    private static List<long> Trim(
        SqliteConnection target,
        SqliteTransaction transaction,
        int retentionCount,
        HashSet<string> sourceKeys)
    {
        var ids = new List<long>();
        var excess = Count(target, transaction) - retentionCount;
        if (excess <= 0)
        {
            return ids;
        }

        // Pass 1: oldest rows whose key is NOT in the source.
        foreach (var (id, key) in OrderedRows(target, transaction))
        {
            if (ids.Count >= excess)
            {
                break;
            }

            if (sourceKeys.Contains(key))
            {
                continue;
            }

            Delete(target, transaction, id);
            ids.Add(id);
        }

        // Pass 2: if still over budget (source itself exceeds retention), drop
        // the oldest remaining rows regardless of origin.
        if (ids.Count < excess)
        {
            foreach (var (id, _) in OrderedRows(target, transaction))
            {
                if (ids.Count >= excess)
                {
                    break;
                }

                if (ids.Contains(id))
                {
                    continue;
                }

                Delete(target, transaction, id);
                ids.Add(id);
            }
        }

        return ids;
    }

    private static int Count(SqliteConnection target, SqliteTransaction transaction)
    {
        using var command = target.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT COUNT(*) FROM items;";
        return Convert.ToInt32(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static IEnumerable<(long Id, string Key)> OrderedRows(SqliteConnection target, SqliteTransaction transaction)
    {
        using var command = target.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT id, kind || '|' || content_hash FROM items ORDER BY created_at ASC, id ASC;";
        using var reader = command.ExecuteReader();
        var rows = new List<(long, string)>();
        while (reader.Read())
        {
            rows.Add((reader.GetInt64(0), reader.GetString(1)));
        }

        return rows;
    }

    private static void Delete(SqliteConnection target, SqliteTransaction transaction, long id)
    {
        using var command = target.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "DELETE FROM items WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id);
        command.ExecuteNonQuery();
    }

    private static void CopyBlob(string sourceRoot, string targetRoot, string relative)
    {
        var from = Path.GetFullPath(Path.Combine(sourceRoot, relative));
        // B-05-R1: a stored relative path must stay inside the source root; a
        // row carrying "..\..\something" would otherwise copy an arbitrary file
        // out of the data root into the target.
        var rootWithSeparator = Path.GetFullPath(sourceRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        if (!from.StartsWith(rootWithSeparator, StringComparison.OrdinalIgnoreCase))
        {
            throw new IOException("blob-outside-source:" + relative);
        }

        if (!File.Exists(from))
        {
            throw new IOException("blob-missing:" + relative);
        }

        var to = Path.GetFullPath(Path.Combine(targetRoot, relative));
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        if (!File.Exists(to))
        {
            File.Copy(from, to);
        }
    }

    private static SqliteConnection Open(string path, bool readOnly)
    {
        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = readOnly ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Private,
        };
        var connection = new SqliteConnection(builder.ToString());
        connection.Open();
        return connection;
    }

    private static List<Row> ReadRows(SqliteConnection connection)
    {
        var rows = new List<Row>();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, kind, content_hash, preview, byte_size, blob_path, created_at, content, search_text
            FROM items ORDER BY created_at ASC, id ASC;
            """;
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            rows.Add(new Row(
                reader.GetInt64(0),
                reader.GetInt32(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetInt64(4),
                reader.IsDBNull(5) ? null : reader.GetString(5),
                reader.GetInt64(6),
                reader.IsDBNull(7) ? null : reader.GetString(7),
                reader.GetString(8)));
        }

        return rows;
    }

    private static List<string> ReadKeys(SqliteConnection connection)
    {
        var keys = new List<string>();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT kind || '|' || content_hash FROM items;";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            keys.Add(reader.GetString(0));
        }

        return keys;
    }

    private static string Key(Row row) => row.Kind.ToString(System.Globalization.CultureInfo.InvariantCulture) + "|" + row.Hash;

    private sealed record Row(
        long Id,
        int Kind,
        string Hash,
        string Preview,
        long ByteSize,
        string? BlobPath,
        long CreatedAt,
        string? Content,
        string SearchText);
}
