namespace ClipSprite.Shell.Settings;

/// <summary>Reads and writes <see cref="ClipSpriteSettings"/>.</summary>
public interface ISettingsStore
{
    /// <summary>
    /// Loads the settings. Never throws: a missing, corrupt or unreadable file
    /// yields the defaults and a diagnostic.
    /// </summary>
    ClipSpriteSettings Load();

    /// <summary>Writes the settings atomically.</summary>
    void Save(ClipSpriteSettings value);
}

/// <summary>What one <see cref="ISettingsStore.Load"/> call did.</summary>
/// <param name="Status">
/// <c>loaded</c>, <c>defaults-missing</c>, <c>corrupt-json</c>,
/// <c>corrupt-type</c> or <c>read-failed</c>.
/// </param>
/// <param name="BackupPath">Where a corrupt original was moved, when it could be.</param>
/// <param name="Warnings">Clamp and migration notes, in order.</param>
public readonly record struct SettingsLoadOutcome(
    string Status,
    string? BackupPath,
    IReadOnlyList<string> Warnings);
