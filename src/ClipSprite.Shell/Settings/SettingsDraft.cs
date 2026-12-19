namespace ClipSprite.Shell.Settings;

/// <summary>Which state the settings bottom bar is showing.</summary>
public enum SettingsSaveState
{
    /// <summary>No unsaved change; the last save (or the loaded file) is current.</summary>
    Saved = 0,

    /// <summary>The draft differs from the saved snapshot.</summary>
    Dirty = 1,

    /// <summary>A save is in flight; both buttons are disabled.</summary>
    Saving = 2,

    /// <summary>The last save threw; the draft is still intact.</summary>
    SaveFailed = 3,
}

/// <summary>
/// One settings edit session: the persisted snapshot and the in-memory draft.
/// </summary>
/// <remarks>
/// The settings window used to write every control change straight to disk.
/// This type is the replacement's single source of truth: controls only ever
/// call <see cref="Update"/>, and only an explicit save promotes the draft to
/// <see cref="Saved"/>. <see cref="IsDirty"/> is record equality, so changing a
/// value and changing it back really does make the window clean again - no
/// separate "touched" flag can drift from the values.
/// </remarks>
public sealed class SettingsDraft
{
    private ClipSpriteSettings _current;

    /// <summary>Starts a clean draft over <paramref name="saved"/>.</summary>
    public SettingsDraft(ClipSpriteSettings saved)
    {
        Saved = saved ?? throw new ArgumentNullException(nameof(saved));
        _current = saved;
    }

    /// <summary>The last successfully persisted snapshot.</summary>
    public ClipSpriteSettings Saved { get; private set; }

    /// <summary>The values the controls currently show.</summary>
    public ClipSpriteSettings Current => _current;

    /// <summary>True when the draft would change the file.</summary>
    public bool IsDirty => !Equals(Saved, _current);

    /// <summary>What the bottom bar shows.</summary>
    public SettingsSaveState State { get; private set; } = SettingsSaveState.Saved;

    /// <summary>
    /// When the last successful save happened, or null for a draft that was
    /// only loaded (a freshly opened window says "已保存" without a time).
    /// </summary>
    public DateTime? SavedAt { get; private set; }

    /// <summary>The failure text for <see cref="SettingsSaveState.SaveFailed"/>.</summary>
    public string? LastError { get; private set; }

    /// <summary>Replaces the draft; never writes anything.</summary>
    public void Update(ClipSpriteSettings next)
    {
        ArgumentNullException.ThrowIfNull(next);

        _current = next;

        if (State != SettingsSaveState.Saving)
        {
            State = IsDirty ? SettingsSaveState.Dirty : SettingsSaveState.Saved;
            LastError = null;
        }
    }

    /// <summary>
    /// Takes a newer persisted snapshot from outside the window (the tray's
    /// pause switch, for example) without discarding an unsaved draft.
    /// </summary>
    /// <remarks>
    /// When the draft was clean it was equal to the old saved value, so it is
    /// safe to move both sides forward. When it was dirty the user's edits stay
    /// exactly as they are; only the baseline they will be compared against
    /// changes, which is what keeps the dirty flag honest.
    /// </remarks>
    public void SyncSaved(ClipSpriteSettings saved)
    {
        ArgumentNullException.ThrowIfNull(saved);

        var wasClean = !IsDirty;
        Saved = saved;

        if (wasClean)
        {
            _current = saved;
            State = SettingsSaveState.Saved;
            LastError = null;
        }
        else if (State != SettingsSaveState.Saving)
        {
            State = SettingsSaveState.Dirty;
        }
    }

    /// <summary>Discards every unsaved change.</summary>
    public void RevertToSaved()
    {
        _current = Saved;
        State = SettingsSaveState.Saved;
        LastError = null;
    }

    /// <summary>Marks the draft as starting a save.</summary>
    public void MarkSaving()
    {
        State = SettingsSaveState.Saving;
        LastError = null;
    }

    /// <summary>Promotes <paramref name="saved"/> after a successful write.</summary>
    public void MarkSaved(ClipSpriteSettings saved, DateTime? savedAt = null)
    {
        ArgumentNullException.ThrowIfNull(saved);

        Saved = saved;
        _current = saved;
        SavedAt = savedAt ?? DateTime.Now;
        State = SettingsSaveState.Saved;
        LastError = null;
    }

    /// <summary>Keeps the draft and records why the write failed.</summary>
    public void MarkSaveFailed(string? reason)
    {
        LastError = string.IsNullOrWhiteSpace(reason) ? "未知错误" : reason;
        State = SettingsSaveState.SaveFailed;
    }
}
