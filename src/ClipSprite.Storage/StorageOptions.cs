namespace ClipSprite.Storage;

/// <summary>Knobs for <see cref="HistoryStore"/>.</summary>
/// <param name="SearchLimit">Default page size when a caller does not pass one.</param>
/// <param name="BusyTimeoutMilliseconds">
/// How long a statement waits for the write lock before failing. Clipboard
/// capture and the history popup use separate connections, so contention is
/// normal rather than exceptional.
/// </param>
/// <param name="UseWriteAheadLog">
/// WAL is what lets the popup read while a capture writes. It also means the
/// database is three files (<c>-wal</c>, <c>-shm</c>) for backup purposes.
/// </param>
public sealed record StorageOptions(
    int SearchLimit = 50,
    int BusyTimeoutMilliseconds = 5_000,
    bool UseWriteAheadLog = true)
{
    /// <summary>The defaults, validated.</summary>
    public StorageOptions Validate()
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(SearchLimit);
        ArgumentOutOfRangeException.ThrowIfNegative(BusyTimeoutMilliseconds);
        return this;
    }
}
