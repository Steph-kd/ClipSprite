using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows.Threading;
using ClipSprite.App.Feedback;
using ClipSprite.Shell.Popup;
using ClipSprite.Shell.Settings;
using ClipSprite.Storage;

namespace ClipSprite.App.ViewModels;

/// <summary>
/// Why the history popup was asked to close (task M2-4J F-1).
/// </summary>
public enum PopupCloseReason
{
    /// <summary>A copy succeeded: the popup closes so the user can paste, unless it is pinned.</summary>
    CopyCompleted = 0,

    /// <summary>The user closed it: the close button, Esc, or a click that took focus away.</summary>
    UserClosed = 1,
}

/// <summary>Everything the history popup shows and does.</summary>
/// <remarks>
/// Reads go through the popup's own <see cref="HistoryStore"/> connection: the
/// capture service writes on its own connection, and one SQLite connection
/// must not be shared across threads. Refresh re-queries rather than patching
/// the collection in place, because a new capture moves an existing row to the
/// front (duplicate) as well as appending, and a re-query is the only thing
/// that gets both right every time.
/// </remarks>
public sealed class HistoryPopupViewModel : INotifyPropertyChanged
{
    /// <summary>How many rows one query reads.</summary>
    public const int QueryLimit = 50;

    private readonly HistoryStore _store;
    private readonly Func<string, Task<bool>> _copyTextAsync;
    private readonly Func<long, Task<bool>>? _copyItemAsync;
    private readonly Func<bool>? _isPaused;
    private readonly Action? _resumeRequested;
    private readonly string? _dataRoot;
    private readonly Action<string> _log;
    private readonly DispatcherTimer _copiedResetTimer;
    private readonly DispatcherTimer _clearArmTimer;
    private readonly ClearConfirmation _clearConfirmation = new();

    private HistorySettings _historySettings;
    private string _searchText = string.Empty;
    private int _selectedIndex = -1;
    private bool _isEmpty = true;
    private PopupMetrics _metrics = HistoryPopupMetrics.Compute(1, 0);
    private bool _isOpen;
    private bool _isClearArmed;

    /// <summary>Creates the view model over a read connection.</summary>
    /// <param name="store">Read connection, owned by the caller.</param>
    /// <param name="copyTextAsync">Writes text back through the capture service's self-write guard.</param>
    /// <param name="historySettings">Preview and retention settings.</param>
    /// <param name="log">Receives diagnostic lines.</param>
    /// <param name="copyItemAsync">
    /// Writes one row back by id, dispatching on its kind (§5.13). When null the
    /// view model falls back to <paramref name="copyTextAsync"/>, which cannot
    /// copy an image or a file list.
    /// </param>
    /// <param name="isPaused">Reads the live pause state for the capsule.</param>
    /// <param name="resumeRequested">Invoked when the capsule is clicked.</param>
    /// <param name="dataRoot">Data root, used to delete blobs when history is cleared.</param>
    public HistoryPopupViewModel(
        HistoryStore store,
        Func<string, Task<bool>> copyTextAsync,
        HistorySettings historySettings,
        Action<string> log,
        Func<long, Task<bool>>? copyItemAsync = null,
        Func<bool>? isPaused = null,
        Action? resumeRequested = null,
        string? dataRoot = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _copyTextAsync = copyTextAsync ?? throw new ArgumentNullException(nameof(copyTextAsync));
        _historySettings = historySettings ?? throw new ArgumentNullException(nameof(historySettings));
        _copyItemAsync = copyItemAsync;
        _isPaused = isPaused;
        _resumeRequested = resumeRequested;
        _dataRoot = dataRoot;
        _log = log ?? (_ => { });

        _copiedResetTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1200) };
        _copiedResetTimer.Tick += (_, _) => ClearJustCopied();

        _clearArmTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _clearArmTimer.Tick += (_, _) => DisarmClear();
    }

    /// <inheritdoc />
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Raised when the list should scroll a row into view.</summary>
    public event Action<int>? ScrollToRequested;

    /// <summary>
    /// Raised when the popup should close, carrying why (task M2-4J F-1). The
    /// window keeps a pinned popup open through
    /// <see cref="PopupCloseReason.CopyCompleted"/> but always honours
    /// <see cref="PopupCloseReason.UserClosed"/>.
    /// </summary>
    public event EventHandler<PopupCloseReason>? CloseRequested;

    /// <summary>
    /// Raised after a copy the user initiated succeeded, before
    /// <see cref="CloseRequested"/> (task M2-4I J-3): the host presents the
    /// feedback while the clicked row is still on screen, then the surface
    /// closes. The request carries the row's screen rectangle, read at the
    /// click - never clipboard content.
    /// </summary>
    public event Action<HistoryCopyRequest>? CopySucceeded;

    /// <summary>The rows currently shown, newest first.</summary>
    public ObservableCollection<HistoryItemViewModel> Items { get; } = [];

    /// <summary>Current filter text.</summary>
    public string SearchText
    {
        get => _searchText;
        set
        {
            if (_searchText == value)
            {
                return;
            }

            _searchText = value ?? string.Empty;
            OnPropertyChanged();

            // The two empty states depend on the query as well as the row
            // count, and the row count can already be zero when the first
            // character is typed - so the setter has to re-announce them or
            // both panels stay visible and paint on top of each other.
            OnPropertyChanged(nameof(IsNoHistoryEmpty));
            OnPropertyChanged(nameof(IsSearchEmpty));
            Refresh();
        }
    }

    /// <summary>Selected row index, or -1.</summary>
    public int SelectedIndex
    {
        get => _selectedIndex;
        set
        {
            if (_selectedIndex == value)
            {
                return;
            }

            _selectedIndex = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Detail));
        }
    }

    /// <summary>True when there is nothing to show, so the empty state is drawn.</summary>
    public bool IsEmpty
    {
        get => _isEmpty;
        private set
        {
            if (_isEmpty == value)
            {
                return;
            }

            _isEmpty = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsListVisible));
            OnPropertyChanged(nameof(IsNoHistoryEmpty));
            OnPropertyChanged(nameof(IsSearchEmpty));
        }
    }

    /// <summary>Inverse of <see cref="IsEmpty"/>, for the list's visibility.</summary>
    public bool IsListVisible => !_isEmpty;

    /// <summary>Height the popup should take, from the shared metrics.</summary>
    public double PopupHeight => _metrics.PopupHeight;

    /// <summary>Height reserved for the row list only.</summary>
    public double ListHeight => _metrics.ListHeight;

    /// <summary>Height of one row at the current preview-line setting.</summary>
    public double RowHeight => _metrics.RowHeight;

    /// <summary>True while the popup is on screen; used by the tray click handler.</summary>
    public bool IsOpen
    {
        get => _isOpen;
        set
        {
            if (_isOpen == value)
            {
                return;
            }

            _isOpen = value;
            OnPropertyChanged();
        }
    }

    /// <summary>Replaces the settings snapshot and re-renders at the new sizes.</summary>
    public void UpdateSettings(HistorySettings historySettings)
    {
        _historySettings = historySettings ?? throw new ArgumentNullException(nameof(historySettings));
        Refresh();
    }

    /// <summary>Re-reads the list.</summary>
    public void Refresh()
    {
        try
        {
            var query = _searchText.Trim();
            var items = query.Length == 0
                ? _store.GetRecent(QueryLimit)
                : _store.Search(query, QueryLimit);

            var previousId = SelectedItem?.Id;

            Items.Clear();
            foreach (var item in items)
            {
                Items.Add(CreateRow(item));
            }

            IsEmpty = Items.Count == 0;

            // The panel choice depends on the query too, and the row count can
            // be zero both before and after a keystroke, so IsEmpty's own
            // change notification is not enough to re-pick the panel.
            OnPropertyChanged(nameof(CurrentEmptyState));
            OnPropertyChanged(nameof(IsNoHistoryEmpty));
            OnPropertyChanged(nameof(IsSearchEmpty));

            if (previousId is not null)
            {
                for (var index = 0; index < Items.Count; index++)
                {
                    if (Items[index].Id == previousId)
                    {
                        SelectedIndex = index;
                        break;
                    }
                }
            }

            // Selection must never point past the end after the list shrank.
            if (SelectedIndex >= Items.Count)
            {
                SelectedIndex = Items.Count - 1;
            }

            ApplyMetrics();
            OnPropertyChanged(nameof(Detail));
        }
        catch (Exception error) when (error is ObjectDisposedException or InvalidOperationException)
        {
            // The connection was closed underneath us (shutdown). Leave the
            // list as it was rather than crash the tray.
            _log("popup-refresh-failed:" + error.GetType().Name + ": " + error.Message);
        }
    }

    /// <summary>Moves the selection by <paramref name="delta"/> and keeps it in view.</summary>
    public void MoveSelection(int delta)
    {
        if (Items.Count == 0)
        {
            return;
        }

        var next = SelectedIndex < 0
            ? (delta > 0 ? 0 : Items.Count - 1)
            : Math.Clamp(SelectedIndex + delta, 0, Items.Count - 1);

        SelectedIndex = next;
        ScrollToRequested?.Invoke(next);
    }

    /// <summary>
    /// Copies the row named by a user-initiated request, and on success raises
    /// <see cref="CopySucceeded"/> with that request (anchor and all) before
    /// raising <see cref="CloseRequested"/> (task M2-4I J-3).
    /// </summary>
    public Task CopyAsync(HistoryCopyRequest request)
    {
        var item = Items.FirstOrDefault(row => row.Id == request.ItemId);
        if (item is null)
        {
            _log("popup-copy: row-missing id=" + request.ItemId);
            return Task.CompletedTask;
        }

        return CopyAsync(item, request);
    }

    /// <summary>Copies one row's full text.</summary>
    public Task CopyAsync(HistoryItemViewModel item)
        => CopyAsync(item, request: null);

    private async Task CopyAsync(HistoryItemViewModel item, HistoryCopyRequest? request)
    {
        ArgumentNullException.ThrowIfNull(item);

        bool copied;
        try
        {
            copied = _copyItemAsync is not null
                ? await _copyItemAsync(item.Id).ConfigureAwait(true)
                : await _copyTextAsync(item.FullText).ConfigureAwait(true);
        }
        catch (Exception error)
        {
            _log("popup-copy-failed:" + error.GetType().Name + ": " + error.Message);
            return;
        }

        if (!copied)
        {
            _log("popup-copy-failed: clipboard write refused");
            return;
        }

        foreach (var row in Items)
        {
            row.JustCopied = ReferenceEquals(row, item);
        }

        OnPropertyChanged(nameof(AnyJustCopied));
        _copiedResetTimer.Stop();
        _copiedResetTimer.Start();

        // Feedback first, close second (J-3): the presenting host reads the
        // clicked row's rectangle, which stops existing once the surface does.
        if (request is not null)
        {
            CopySucceeded?.Invoke(request.Value);
        }

        // A copy is the end of the interaction: the popup closes so the user
        // can paste where they were - unless it is pinned (task M2-4J F-1),
        // which the window decides on the reason alone.
        CloseRequested?.Invoke(this, PopupCloseReason.CopyCompleted);
    }

    /// <summary>True while some row shows the copied confirmation.</summary>
    public bool AnyJustCopied => Items.Any(row => row.JustCopied);

    /// <summary>Deletes one row, with no confirmation.</summary>
    public void Delete(HistoryItemViewModel item)
    {
        ArgumentNullException.ThrowIfNull(item);

        try
        {
            _store.Delete(item.Id);
        }
        catch (Exception error) when (error is ObjectDisposedException or Microsoft.Data.Sqlite.SqliteException)
        {
            _log("popup-delete-failed:" + error.GetType().Name + ": " + error.Message);
            return;
        }

        // The row's picture is unreferenced the moment the row is gone, so the
        // blob has to go with it; the next capture's cleanup would not run until
        // something else is copied, which for a deleted image may be never.
        DeleteOrphanBlobs();

        var index = Items.IndexOf(item);
        if (index >= 0)
        {
            Items.RemoveAt(index);
        }

        IsEmpty = Items.Count == 0;
        ApplyMetrics();

        if (Items.Count == 0)
        {
            SelectedIndex = -1;
        }
        else
        {
            SelectedIndex = Math.Min(index, Items.Count - 1);
        }
    }

    /// <summary>Copies the selected row, if any.</summary>
    public Task CopySelectedAsync()
        => SelectedItem is { } item ? CopyAsync(item) : Task.CompletedTask;

    /// <summary>Deletes the selected row, if any.</summary>
    public void DeleteSelected()
    {
        if (SelectedItem is { } item)
        {
            Delete(item);
        }
    }

    /// <summary>The selected row, or null.</summary>
    public HistoryItemViewModel? SelectedItem
        => SelectedIndex >= 0 && SelectedIndex < Items.Count ? Items[SelectedIndex] : null;

    /// <summary>
    /// The fixed 160 px detail pane's content for the selected row. Rebuilt on
    /// every selection change and every refresh; never reads the clipboard.
    /// </summary>
    public HistoryDetail Detail => HistoryDetailBuilder.Build(SelectedItem?.Source, _dataRoot);

    /// <summary>True when a search ran and matched nothing, which has its own wording.</summary>
    /// <remarks>
    /// The two empty panels are mutually exclusive, and the rule lives in
    /// <see cref="EmptyStatePolicy"/> rather than here so it can be unit-tested.
    /// Both panels used to be bound to <see cref="IsEmpty"/> alone, so a search
    /// with no hits drew both centre texts in the same spot and their lines
    /// overlapped - what looked like ghosted, doubled characters (2026-11-12).
    /// </remarks>
    public bool IsSearchEmpty => CurrentEmptyState == Shell.Popup.EmptyState.NoMatches;

    /// <summary>True when history itself is empty, which has the first-run wording.</summary>
    public bool IsNoHistoryEmpty => CurrentEmptyState == Shell.Popup.EmptyState.NoHistory;

    /// <summary>Which centre panel is visible right now.</summary>
    public Shell.Popup.EmptyState CurrentEmptyState => EmptyStatePolicy.Decide(Items.Count, _searchText);

    /// <summary>True when the pause capsule is shown.</summary>
    public bool IsPaused => _isPaused?.Invoke() ?? false;

    /// <summary>True after the first click on "清空", until the second click or the 3 s timeout.</summary>
    /// <remarks>The state itself lives in <see cref="ClearConfirmation"/>, which is unit-tested.</remarks>
    public bool IsClearArmed
    {
        get => _isClearArmed;
        private set
        {
            if (_isClearArmed == value)
            {
                return;
            }

            _isClearArmed = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ClearLabel));
        }
    }

    /// <summary>What the clear button says: the second click executes.</summary>
    public string ClearLabel => _clearConfirmation.Label;

    /// <summary>The user clicked the clear button.</summary>
    /// <remarks>
    /// A single mis-click must not wipe the history, so the first click only
    /// arms the button; the second one within three seconds clears. Anything
    /// else - the timeout, the popup closing, another click elsewhere - disarms
    /// it again.
    /// </remarks>
    public void RequestClear()
    {
        if (!_clearConfirmation.Request(DateTimeOffset.UtcNow))
        {
            IsClearArmed = true;
            _clearArmTimer.Stop();
            _clearArmTimer.Start();
            return;
        }

        ExecuteClear();
    }

    /// <summary>Clears every row and every unreferenced blob.</summary>
    public void ExecuteClear()
    {
        DisarmClear();

        try
        {
            _store.Clear();
            DeleteOrphanBlobs();
        }
        catch (Exception error) when (error is ObjectDisposedException or Microsoft.Data.Sqlite.SqliteException)
        {
            _log("popup-clear-failed:" + error.GetType().Name + ": " + error.Message);
            return;
        }

        Items.Clear();
        IsEmpty = true;
        SelectedIndex = -1;
        OnPropertyChanged(nameof(IsNoHistoryEmpty));
        OnPropertyChanged(nameof(IsSearchEmpty));
        ApplyMetrics();
        _log("popup-clear: executed");
    }

    /// <summary>Cancels an armed clear.</summary>
    public void DisarmClear()
    {
        _clearArmTimer.Stop();
        _clearConfirmation.Disarm();
        IsClearArmed = false;
    }

    /// <summary>The user clicked the pause capsule.</summary>
    public void RequestResume()
    {
        _resumeRequested?.Invoke();
        OnPropertyChanged(nameof(IsPaused));
    }

    /// <summary>Re-reads the pause state after the tray changed it.</summary>
    public void RefreshPaused() => OnPropertyChanged(nameof(IsPaused));

    private HistoryItemViewModel CreateRow(Core.History.ClipItem item)
    {
        var row = new HistoryItemViewModel(item, _historySettings.PreviewLines, _historySettings.PreviewCharsPerLine, _dataRoot);
        row.OnJustCopiedChanged += _ => OnPropertyChanged(nameof(AnyJustCopied));
        return row;
    }

    private void DeleteOrphanBlobs()
    {
        if (_dataRoot is null)
        {
            return;
        }

        try
        {
            var blobs = new BlobStore(Path.Combine(_dataRoot, BlobStore.BlobsFolder));
            _ = blobs.DeleteOrphans(_dataRoot, _store.GetReferencedBlobPaths());
        }
        catch (Exception error)
        {
            _log("popup-blob-cleanup-failed:" + error.GetType().Name);
        }
    }

    private void ApplyMetrics()
    {
        _metrics = HistoryPopupMetrics.Compute(_historySettings.PreviewLines, Items.Count);
        OnPropertyChanged(nameof(PopupHeight));
        OnPropertyChanged(nameof(ListHeight));
        OnPropertyChanged(nameof(RowHeight));
    }

    private void ClearJustCopied()
    {
        _copiedResetTimer.Stop();
        foreach (var row in Items)
        {
            row.JustCopied = false;
        }

        OnPropertyChanged(nameof(AnyJustCopied));
    }

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
