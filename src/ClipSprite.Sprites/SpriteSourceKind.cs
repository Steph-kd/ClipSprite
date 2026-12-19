namespace ClipSprite.Sprites;

/// <summary>Where a sprite's pixels come from.</summary>
/// <remarks>
/// <para>
/// The axis is provenance, not encoding: <see cref="SystemEmoji"/> sprites are
/// drawn from a font and have no file behind them, while
/// <see cref="CustomImage"/> sprites are a user's own image, copied into the
/// data root and referenced by path. The encoding of a custom sprite is a
/// separate question, answered by <see cref="SpriteFormat"/>.
/// </para>
/// <para>
/// M1-2B introduced this meaning for the name. The enum that previously held it
/// — the decoder's answer about the bytes — is now <see cref="SpriteFormat"/>.
/// </para>
/// </remarks>
public enum SpriteSourceKind
{
    /// <summary>A system Emoji glyph rendered from the platform font.</summary>
    SystemEmoji = 0,

    /// <summary>A user-supplied image file copied into the data root.</summary>
    CustomImage = 1,

    /// <summary>A built-in image embedded in the application assembly.</summary>
    BuiltInImage = 2,
}
