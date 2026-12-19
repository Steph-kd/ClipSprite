using Microsoft.Data.Sqlite;

namespace ClipSprite.Storage.Migration;

/// <summary>
/// A read-only look at one history database (task M2-4F S9): how many rows it
/// holds, its highest id and creation time, and <c>PRAGMA integrity_check</c>.
/// </summary>
/// <param name="Path">The database file that was read.</param>
/// <param name="Count">Rows in <c>items</c> (the history table).</param>
/// <param name="MaxId">Highest <c>id</c>, or null when the table is empty.</param>
/// <param name="MaxCreatedAt">Newest <c>created_at</c>, or null.</param>
/// <param name="IntegrityCheck">The pragma's result; <c>ok</c> when healthy.</param>
public sealed record HistoryDatabaseSnapshot(
    string Path,
    int Count,
    long? MaxId,
    string? MaxCreatedAt,
    string IntegrityCheck)
{
    /// <summary>
    /// Reads one database without writing to it: the connection is opened
    /// read-only and the pragma runs against that same connection, so no
    /// journal, WAL or lock file is created next to the caller's data.
    /// </summary>
    public static HistoryDatabaseSnapshot Inspect(string databasePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadOnly,
            Cache = SqliteCacheMode.Private,
        };

        using var connection = new SqliteConnection(builder.ToString());
        connection.Open();

        var count = 0;
        long? maxId = null;
        string? maxCreatedAt = null;
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT COUNT(*), MAX(id), MAX(created_at) FROM items";
            using var reader = command.ExecuteReader();
            if (reader.Read())
            {
                count = reader.IsDBNull(0) ? 0 : reader.GetInt32(0);
                maxId = reader.IsDBNull(1) ? null : reader.GetInt64(1);
                // created_at is an INTEGER column; keep the value in the report
                // as text so a JS reader does not lose the 64-bit precision.
                maxCreatedAt = reader.IsDBNull(2)
                    ? null
                    : Convert.ToString(reader.GetValue(2), System.Globalization.CultureInfo.InvariantCulture);
            }
        }

        var integrity = "unknown";
        using (var pragma = connection.CreateCommand())
        {
            pragma.CommandText = "PRAGMA integrity_check";
            integrity = pragma.ExecuteScalar() as string ?? "unknown";
        }

        return new HistoryDatabaseSnapshot(databasePath, count, maxId, maxCreatedAt, integrity);
    }
}
