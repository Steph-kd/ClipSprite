namespace ClipSprite.Shell.Popup;

/// <summary>Which centre panel the popup draws when it has no rows to show.</summary>
public enum EmptyState
{
    /// <summary>Rows are shown; no centre panel at all.</summary>
    None,

    /// <summary>History itself is empty: the first-run wording.</summary>
    NoHistory,

    /// <summary>A search ran and matched nothing: its own wording.</summary>
    NoMatches,
}

/// <summary>
/// Decides which empty panel is visible (task book §5.4).
/// </summary>
/// <remarks>
/// <para>
/// The two panels are mutually exclusive, and that is the whole point of this
/// type: binding both of them to "the row list is empty" drew the first-run
/// text and the no-match text into the same centre spot at the same time, so
/// the lines overlapped and read as ghosted, doubled characters. Reported by
/// the user on 2026-11-12 while typing a search.
/// </para>
/// <para>
/// It lives here rather than in the view model because ClipSprite.App is a
/// WinExe that the test projects do not reference; the rule is pure, so it can
/// be tested directly.
/// </para>
/// </remarks>
public static class EmptyStatePolicy
{
    /// <summary>Picks the panel for a row count and the current query.</summary>
    /// <param name="rowCount">Rows the last query returned.</param>
    /// <param name="query">Text in the search box; whitespace counts as no query.</param>
    public static EmptyState Decide(int rowCount, string? query)
    {
        if (rowCount > 0)
        {
            return EmptyState.None;
        }

        return string.IsNullOrWhiteSpace(query) ? EmptyState.NoHistory : EmptyState.NoMatches;
    }
}
