namespace ClipSprite.Sprites;

/// <summary>The outcome of one attempt to import a user's sprite file.</summary>
/// <param name="IsAccepted">True when the sprite is usable and stored.</param>
/// <param name="Reason">
/// A short machine-readable code when <see cref="IsAccepted"/> is false, e.g.
/// <c>source-missing</c> or <c>file-too-large:12000000</c>. Never null on a
/// rejection.
/// </param>
/// <param name="Sprite">The stored sprite on acceptance; null on rejection.</param>
/// <param name="Reused">
/// True when the same content was already stored and the existing blob was
/// reused rather than a second copy written.
/// </param>
/// <param name="Warning">
/// A short machine-readable code when the import succeeded but the user should
/// know something; null on a plain success. <c>no-alpha</c> means the picture
/// has no transparent pixel at all, so the sample's checkerboard would show
/// through as a printed pattern (task M2-4I J-5). Never blocks the import.
/// </param>
public sealed record ImportResult(
    bool IsAccepted,
    string? Reason,
    SpriteDefinition? Sprite,
    bool Reused,
    string? Warning = null)
{
    /// <summary>The import succeeded.</summary>
    public static ImportResult Accepted(SpriteDefinition sprite, bool reused, string? warning = null)
    {
        ArgumentNullException.ThrowIfNull(sprite);
        return new ImportResult(IsAccepted: true, Reason: null, sprite, Reused: reused, Warning: warning);
    }

    /// <summary>The import was refused and nothing was written.</summary>
    public static ImportResult Rejected(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        return new ImportResult(IsAccepted: false, reason, Sprite: null, Reused: false);
    }
}
