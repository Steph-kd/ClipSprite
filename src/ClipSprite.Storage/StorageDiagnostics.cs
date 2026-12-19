namespace ClipSprite.Storage;

/// <summary>What the loaded SQLite engine actually is.</summary>
/// <param name="SqliteVersion">From <c>sqlite_version()</c>.</param>
/// <param name="Fts5Compiled">Whether <c>ENABLE_FTS5</c> appears in <c>pragma_compile_options</c>.</param>
/// <param name="TrigramTokenizerAvailable">
/// Whether a table with <c>tokenize='trigram'</c> could actually be created.
/// Compiled-in FTS5 alone does not prove this: the tokenizer has to be present
/// and the SQLite old enough to have it.
/// </param>
/// <param name="JournalMode">The live <c>journal_mode</c>.</param>
/// <param name="ItemCount">Rows in <c>items</c>.</param>
/// <param name="FtsRowCount">Rows in <c>items_fts</c>; must track <paramref name="ItemCount"/>.</param>
/// <param name="DatabaseBytes">Size of the main database file.</param>
/// <param name="WalBytes">Size of the write-ahead log, or 0 when it does not exist.</param>
/// <param name="DatabasePath">Absolute path of the database file.</param>
/// <param name="LastSearch">What the most recent <see cref="HistoryStore.Search"/> actually did.</param>
public sealed record StorageDiagnostics(
    string SqliteVersion,
    bool Fts5Compiled,
    bool TrigramTokenizerAvailable,
    string JournalMode,
    long ItemCount,
    long FtsRowCount,
    long DatabaseBytes,
    long WalBytes,
    string DatabasePath,
    SearchDiagnostics? LastSearch);

/// <summary>How a search was executed, recorded so a downgrade is never silent.</summary>
/// <param name="Query">The caller's query.</param>
/// <param name="Strategy">Which mechanism ran.</param>
/// <param name="ScalarCount">Unicode scalar count of the query, which is what picks the strategy.</param>
/// <param name="ResultCount">Rows returned.</param>
/// <param name="ElapsedMicroseconds">Wall time for the query.</param>
/// <param name="Reason">Why that strategy was chosen.</param>
public sealed record SearchDiagnostics(
    string Query,
    SearchStrategy Strategy,
    int ScalarCount,
    int ResultCount,
    long ElapsedMicroseconds,
    string Reason);

/// <summary>Which mechanism answered a search.</summary>
public enum SearchStrategy
{
    /// <summary>FTS5 <c>MATCH</c> through the trigram tokenizer - substring semantics, indexed.</summary>
    TrigramMatch = 0,

    /// <summary>
    /// A <c>LIKE '%...%'</c> scan over <c>items.preview</c>.
    /// </summary>
    /// <remarks>
    /// Used only when the query has fewer than three characters, because a
    /// trigram index stores three-character sequences and a one- or two-character
    /// query has no complete trigram to look up. This is an explicit, recorded
    /// branch, not a fallback that happens when something is broken: if the
    /// trigram index itself is missing the store refuses to open at all.
    /// </remarks>
    SubstringLike = 1,
}
